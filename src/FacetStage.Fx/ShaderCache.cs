using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace FacetStage.Fx;

/// <summary>
/// Keeps compiled shaders and expanded effects as files, so that only the first start has to compile. Several threads and programs may
/// use one folder. When files cannot be written or read, everything still works, only slower.
/// </summary>
public sealed class ShaderCache(string folder)
{
    /// <summary>Written in front of every entry, followed by the SHA-256 of the bytecode and the bytecode.</summary>
    private static ReadOnlySpan<byte> Magic => "MMDNSC1\n"u8;

    private readonly ConcurrentDictionary<string, Lazy<byte[]>> _running = new();
    private readonly ConcurrentDictionary<string, (byte[] Record, ShaderHostException Error)> _failures = new();

    /// <summary>%LOCALAPPDATA%\FacetStage\ShaderCache.</summary>
    public static ShaderCache Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FacetStage", "ShaderCache"));

    public string Folder { get; } = folder;

    /// <summary>
    /// The stored bytecode for the key (hexadecimal digits), or that of <paramref name="make"/>, which is stored.
    /// Threads that want the same key at the same time share one call; failures are not stored. A crash or a limit of the
    /// compiler is shared too, because it would only cost the same time again.
    /// </summary>
    public byte[] Get(string key, Func<byte[]> make)
    {
        var own = new Lazy<byte[]>(() =>
        {
            if (Read(key) is { } stored)
            {
                return stored;
            }

            var made = make();
            Write(key, made);
            return made;
        });
        var shared = _running.GetOrAdd(key, own);
        try
        {
            return shared.Value;
        }
        catch (Exception error) when (shared != own && error is not ShaderHostException { IsLasting: true })
        {
            // The message of the other caller names the other caller's file.
            return make();
        }
        finally
        {
            _running.TryRemove(new KeyValuePair<string, Lazy<byte[]>>(key, shared));
        }
    }

    /// <summary>A hash of the parts, each with its length.</summary>
    internal static string Key(params ReadOnlySpan<string> parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (var part in parts)
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>
    /// What was noted when the compiler could not expand an effect, to be compared as a stored entry is, and the reason.
    /// Only in memory: after an update or on another day it may be better.
    /// </summary>
    internal (byte[] Record, ShaderHostException Error)? FailureOf(string key) => _failures.TryGetValue(key, out var failure) ? failure : null;

    internal void RememberFailure(string key, byte[] record, ShaderHostException error) => _failures[key] = (record, error);

    internal string FileOf(string key) => Path.Combine(Folder, key[..2], key + ".bin");

    /// <summary>Null when there is no entry or a damaged one.</summary>
    internal byte[]? Read(string key)
    {
        try
        {
            var path = FileOf(key);
            if (!File.Exists(path))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var start = Magic.Length + SHA256.HashSizeInBytes;
            if (bytes.Length <= start || !bytes.AsSpan().StartsWith(Magic))
            {
                return null;
            }

            return SHA256.HashData(bytes.AsSpan(start)).AsSpan().SequenceEqual(bytes.AsSpan(Magic.Length, SHA256.HashSizeInBytes)) ? bytes[start..] : null;
        }
        catch (Exception error) when (IsFileProblem(error))
        {
            return null;
        }
    }

    /// <summary>Under another name first: nobody can see half an entry.</summary>
    internal void Write(string key, byte[] shader)
    {
        string? temporary = null;
        try
        {
            var path = FileOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            using (var file = new FileStream(temporary, FileMode.CreateNew))
            {
                file.Write(Magic);
                file.Write(SHA256.HashData(shader));
                file.Write(shader);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (IsFileProblem(error))
        {
            Discard(temporary);
        }
    }

    private static void Discard(string? path)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
        catch (Exception error) when (IsFileProblem(error))
        {
            // It stays behind; nothing reads it.
        }
    }

    private static bool IsFileProblem(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException;
}
