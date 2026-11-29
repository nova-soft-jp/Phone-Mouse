using System.IO;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Http;

namespace PhoneMouse.Desktop;

internal sealed class PhotoReceiver
{
    private const int MaxBytes = 20 * 1024 * 1024;
    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");
    private readonly SemaphoreSlim uploadSlot = new(1);

    public async Task ReceiveAsync(HttpContext context, Func<bool> isAuthorized)
    {
        if (!isAuthorized())
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (context.Request.ContentType != "application/octet-stream")
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }
        if (context.Request.ContentLength > MaxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }
        if (!uploadSlot.Wait(0))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        string? temporaryPath = null;
        try
        {
            var header = new byte[64];
            var body = context.Request.Body;
            var headerLength = await body.ReadAtLeastAsync(header, header.Length, false, timeout.Token);
            var extension = GetExtension(header.AsSpan(0, headerLength));
            if (extension is null)
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }

            var directory = Path.Combine(GetDownloadsPath(), "Phone-Mouse");
            Directory.CreateDirectory(directory);
            var id = Guid.NewGuid().ToString("N");
            temporaryPath = Path.Combine(directory, $".{id}.upload");
            await using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await file.WriteAsync(header.AsMemory(0, headerLength), timeout.Token);
                var buffer = new byte[81920];
                var total = headerLength;
                int count;
                while ((count = await body.ReadAsync(buffer, timeout.Token)) != 0)
                {
                    total += count;
                    if (total > MaxBytes)
                    {
                        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                        return;
                    }
                    await file.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                }
            }

            timeout.Token.ThrowIfCancellationRequested();
            if (!isAuthorized())
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var name = $"Phone-Mouse_{DateTime.Now:yyyyMMdd_HHmmss}_{id[..12]}.{extension}";
            File.Move(temporaryPath, Path.Combine(directory, name));
            temporaryPath = null;
            context.Response.StatusCode = StatusCodes.Status201Created;
        }
        catch (OperationCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status408RequestTimeout;
        }
        catch (BadHttpRequestException ex)
        {
            context.Response.StatusCode = ex.StatusCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
        finally
        {
            uploadSlot.Release();
            if (temporaryPath is not null)
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string? GetExtension(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff) return "jpg";
        if (header.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return "png";
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8)) return "gif";
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return "webp";
        if (header.Length < 16 || !header[4..8].SequenceEqual("ftyp"u8)) return null;

        var boxLength = Math.Min((uint)header.Length, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header));
        string? heif = null;
        for (var offset = 8; offset + 4 <= boxLength; offset += 4)
        {
            if (offset == 12) continue; // The minor version is not a brand.
            var brand = header.Slice(offset, 4);
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return "avif";
            if (brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) ||
                brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("hevx"u8))
                heif = "heic";
            else if (heif is null && (brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8)))
                heif = "heif";
        }
        return heif;
    }

    private static string GetDownloadsPath()
    {
        var id = DownloadsFolder;
        var result = SHGetKnownFolderPath(ref id, 0, 0, out var path);
        try
        {
            if (result == 0 && Marshal.PtrToStringUni(path) is { Length: > 0 } downloads) return downloads;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, nint token, out nint path);
}
