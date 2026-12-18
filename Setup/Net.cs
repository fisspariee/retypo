using Retypo;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Retypo.Updates;

namespace RetypoSetup;

/// <summary>Downloads over HTTPS with size limits and progress.</summary>
internal static class Net
{
    private static readonly HttpClient Http = Make();

    private static HttpClient Make()
    {
        // .NET Framework 4.8 uses the system's TLS settings; make sure TLS 1.2 is allowed on older setups.
        if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RetypoSetup/2.4");
        return c;
    }

    public static async Task<byte[]> GetBytesAsync(string url, int max, CancellationToken ct)
    {
        Require(url);
        using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} ({url})");
            if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException(L.T("ответ слишком большой"));
            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length > max) throw new InvalidDataException(L.T("ответ слишком большой"));
            return bytes;
        }
    }

    /// <summary>Streams a file to disk; refuses anything larger than expected.</summary>
    public static async Task DownloadAsync(string url, string path, long expected, long max, Action<long, long> progress, CancellationToken ct)
    {
        Require(url);
        using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode} ({url})");
            long total = resp.Content.Headers.ContentLength ?? expected;
            if (expected > 0 && resp.Content.Headers.ContentLength is long len && len != expected)
                throw new InvalidDataException(L.T("размер файла на сервере не совпадает"));
            if (total > max) throw new InvalidDataException(L.T("файл слишком большой"));
            using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[81920];
                long got = 0;
                int n;
                while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                {
                    got += n;
                    if (got > max || (expected > 0 && got > expected)) throw new InvalidDataException(L.T("файл больше ожидаемого"));
                    await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                    progress(got, total);
                }
            }
        }
    }

    private static void Require(string url)
    {
        if (!ReleaseManifest.IsAllowedUrl(url)) throw new InvalidDataException(L.T("разрешены только HTTPS-ссылки"));
    }

    /// <summary>Downloads and checks the signed description of the latest Retypo release.</summary>
    public static async Task<ReleaseManifest> LatestReleaseAsync(CancellationToken ct)
    {
        var manifest = await GetBytesAsync(ReleaseManifest.LatestUrl(ReleaseManifest.ManifestName), ReleaseManifest.MaxManifestBytes, ct).ConfigureAwait(false);
        var sig = await GetBytesAsync(ReleaseManifest.LatestUrl(ReleaseManifest.SignatureName), 1024, ct).ConfigureAwait(false);
        var m = ReleaseManifest.Verify(manifest, sig);
        m.RawManifest = manifest;
        m.RawSignature = sig;
        return m;
    }
}

/// <summary>The .NET 10 Desktop Runtime that Retypo needs.</summary>
internal static class DotNet
{
    public const string Channel = "10.0";
    private const string MetadataUrl = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";
    private const string FileName = "windowsdesktop-runtime-win-x64.exe";

    public sealed class Download
    {
        public string Url = "", Sha512 = "", Version = "";
    }

    public static bool IsInstalled()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        // On ARM64 Windows the x64 runtime lives in dotnet\x64.
        foreach (var root in new[] { Path.Combine(pf, "dotnet"), Path.Combine(pf, "dotnet", "x64") })
        {
            var dir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(dir)) continue;
            foreach (var d in Directory.GetDirectories(dir, Channel + ".*"))
                if (File.Exists(Path.Combine(d, "System.Windows.Forms.dll"))) return true;
        }
        return false;
    }

    /// <summary>Finds the latest runtime installer and its SHA-512 in Microsoft's official release list.</summary>
    public static async Task<Download> FindAsync(CancellationToken ct)
    {
        var json = System.Text.Encoding.UTF8.GetString(await Net.GetBytesAsync(MetadataUrl, 16 * 1024 * 1024, ct).ConfigureAwait(false));
        // Releases are listed newest first; the first entry for this file is the latest one.
        var obj = Regex.Match(json, "\\{[^{}]*\"name\"\\s*:\\s*\"" + Regex.Escape(FileName) + "\"[^{}]*\\}");
        if (!obj.Success) throw new InvalidDataException(L.T("не нашёл .NET Desktop Runtime в списке Microsoft"));
        var url = Regex.Match(obj.Value, "\"url\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
        var hash = Regex.Match(obj.Value, "\"hash\"\\s*:\\s*\"([0-9a-fA-F]{128})\"").Groups[1].Value;
        var ver = Regex.Match(url, "/(\\d+\\.\\d+\\.\\d+)/").Groups[1].Value;
        if (!url.StartsWith("https://builds.dotnet.microsoft.com/", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://dotnetcli.azureedge.net/", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://download.visualstudio.microsoft.com/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("неожиданный адрес загрузки .NET: ") + url);
        if (hash.Length != 128) throw new InvalidDataException(L.T("нет контрольной суммы .NET"));
        return new Download { Url = url, Sha512 = hash.ToLowerInvariant(), Version = ver };
    }

    /// <summary>SHA-512 from Microsoft's list plus a valid Microsoft Authenticode signature.</summary>
    public static void Verify(string path, Download d)
    {
        string sha;
        using (var s = File.OpenRead(path))
        using (var h = SHA512.Create()) sha = ReleaseManifest.Hex(h.ComputeHash(s));
        if (!string.Equals(sha, d.Sha512, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T(".NET: контрольная сумма не совпадает"));
        Authenticode.RequireMicrosoft(path);
    }
}

/// <summary>Checks a file's digital signature with Windows (WinVerifyTrust).</summary>
internal static class Authenticode
{
    private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WINTRUST_DATA data);

    public static bool IsTrusted(string path)
    {
        var file = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(file, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,          // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 1,       // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 0,
                dwProvFlags = 0,         // the file's SHA-512 already matched Microsoft's list over HTTPS
            };
            return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data) == 0;
        }
        finally { Marshal.FreeHGlobal(pFile); }
    }

    public static void RequireMicrosoft(string path)
    {
        if (!IsTrusted(path)) throw new InvalidDataException(L.T("у установщика .NET нет действительной цифровой подписи"));
        var subject = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).Subject;
        if (subject.IndexOf("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) < 0)
            throw new InvalidDataException(L.T("установщик .NET подписан не Microsoft: ") + subject);
    }
}
