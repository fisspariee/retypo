using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Retypo.Updates;

// Shared by the app (.NET 10) and the installer (.NET Framework 4.8): keep to APIs both have.

/// <summary>One file of a release.</summary>
internal sealed class ReleaseFile
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

/// <summary>
/// A signed description of a release: its version and the size and SHA-256 of every file.
/// The developer signs it with a private ECDSA P-256 key that never leaves their PC; the app and the
/// installer carry only the public half (below) and refuse any update whose signature doesn't match.
/// So even someone who takes over the GitHub account or the download can't push their own exe.
/// </summary>
internal sealed class ReleaseManifest
{
    /// <summary>Public GitHub repository that holds the release files.</summary>
    public const string Repo = "fisspariee/retypo-releases";
    public const string ManifestName = "retypo-release.txt", SignatureName = "retypo-release.sig";
    public const string AppExe = "Retypo.exe", SetupExe = "RetypoSetup.exe";
    private const string Header = "retypo-release 1";

    // Public key for checking release signatures (ECDSA P-256).
    private const string PublicX = "C7cNLsGlcnACV4KAcwequnVbWYvnQOzttXwIT74Ugac=";
    private const string PublicY = "fK9Fnj8M9LRcRTu5MafIFo9d9R3dNQJ6v+Y6ZNUnzb4=";

    public const int MaxManifestBytes = 16 * 1024;
    public const long MaxFileBytes = 300L * 1024 * 1024;

    /// <summary>Only these files may be installed or replaced by an update.</summary>
    private static readonly string[] AllowedFiles = { AppExe, SetupExe };

    public Version Version { get; set; } = new Version(0, 0, 0);
    public List<ReleaseFile> Files { get; } = new List<ReleaseFile>();
    /// <summary>The exact signed bytes, kept so they can be saved next to the downloaded files.</summary>
    public byte[]? RawManifest { get; set; }
    public byte[]? RawSignature { get; set; }

    /// <summary>
    /// Where releases are downloaded from. RETYPO_RELEASES can point to a local test server with the same layout;
    /// that's safe because every file must still match the developer's signature.
    /// </summary>
    public static string ReleasesBase
    {
        get
        {
            var test = Environment.GetEnvironmentVariable("RETYPO_RELEASES");
            return !string.IsNullOrEmpty(test) && IsAllowedUrl(test) ? test!.TrimEnd('/') : "https://github.com/" + Repo + "/releases";
        }
    }

    public static string LatestUrl(string asset) => ReleasesBase + "/latest/download/" + asset;
    public string AssetUrl(string asset) => ReleasesBase + "/download/v" + Version.ToString(3) + "/" + asset;
    public static string ReleasesPage => "https://github.com/" + Repo + "/releases";

    /// <summary>HTTPS only (plain HTTP just for a test server on this PC).</summary>
    public static bool IsAllowedUrl(string url) =>
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("http://localhost:", StringComparison.OrdinalIgnoreCase);

    public ReleaseFile? Find(string name)
    {
        foreach (var f in Files)
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

    /// <summary>Checks the signature first, then parses. Throws InvalidDataException if anything is wrong.</summary>
    public static ReleaseManifest Verify(byte[] manifest, byte[] signatureFile)
    {
        if (manifest.Length == 0 || manifest.Length > MaxManifestBytes)
            throw new InvalidDataException(L.T("неверный размер описания релиза"));
        if (!VerifySignature(manifest, DecodeSignature(signatureFile)))
            throw new InvalidDataException(L.T("подпись релиза не совпадает — файл подделан или повреждён"));
        var m = Parse(Encoding.UTF8.GetString(manifest));
        m.RawManifest = manifest;
        m.RawSignature = signatureFile;
        return m;
    }

    /// <summary>The .sig file is the base64 of a 64-byte P1363 (r||s) signature.</summary>
    public static byte[] DecodeSignature(byte[] file)
    {
        try
        {
            var sig = Convert.FromBase64String(Encoding.ASCII.GetString(file).Trim());
            return sig.Length == 64 ? sig : new byte[0];
        }
        catch (FormatException) { return new byte[0]; }
    }

    public static bool VerifySignature(byte[] data, byte[] signature)
    {
        if (signature.Length != 64 || PublicX.StartsWith("PUBLIC", StringComparison.Ordinal)) return false;
        var p = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Convert.FromBase64String(PublicX), Y = Convert.FromBase64String(PublicY) },
        };
        using (var ec = ECDsa.Create(p))
            return ec.VerifyData(data, signature, HashAlgorithmName.SHA256);
    }

    public static ReleaseManifest Parse(string text)
    {
        var m = new ReleaseManifest();
        bool header = false, version = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (!header)
            {
                if (line != Header) throw new InvalidDataException(L.T("неизвестный формат описания релиза"));
                header = true;
                continue;
            }
            var p = line.Split(' ');
            switch (p[0])
            {
                case "version" when p.Length == 2:
                    m.Version = Norm(Version.Parse(p[1]));
                    version = true;
                    break;
                case "file" when p.Length == 4:
                    if (Array.IndexOf(AllowedFiles, p[1]) < 0) break; // a future file this version doesn't know: skip it
                    long size = long.Parse(p[2], CultureInfo.InvariantCulture);
                    if (size <= 0 || size > MaxFileBytes || !IsSha256(p[3])) throw new InvalidDataException(L.T("неверная строка файла"));
                    m.Files.Add(new ReleaseFile { Name = p[1], Size = size, Sha256 = p[3].ToLowerInvariant() });
                    break;
            }
        }
        if (!version || m.Find(AppExe) == null) throw new InvalidDataException(L.T("в описании релиза нет версии или Retypo.exe"));
        return m;
    }

    public string Format()
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        sb.Append("version ").Append(Version.ToString(3)).Append('\n');
        foreach (var f in Files)
            sb.Append("file ").Append(f.Name).Append(' ').Append(f.Size.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(f.Sha256).Append('\n');
        return sb.ToString();
    }

    /// <summary>Throws if the file on disk isn't exactly the one in the manifest.</summary>
    public static void CheckFile(ReleaseFile f, string path)
    {
        var len = new FileInfo(path).Length;
        if (len != f.Size) throw new InvalidDataException(f.Name + L.T(": размер не совпадает"));
        if (!string.Equals(Sha256OfFile(path), f.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(f.Name + L.T(": контрольная сумма не совпадает"));
    }

    public static string Sha256OfFile(string path)
    {
        using (var s = File.OpenRead(path))
        using (var h = SHA256.Create())
            return Hex(h.ComputeHash(s));
    }

    public static string Hex(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static bool IsSha256(string s)
    {
        if (s.Length != 64) return false;
        foreach (var c in s)
            if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F')) return false;
        return true;
    }

    /// <summary>"2.4" and "2.4.0.0" both become 2.4.0, so versions compare the way people expect.</summary>
    public static Version Norm(Version? v) =>
        v == null ? new Version(0, 0, 0) : new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
}
