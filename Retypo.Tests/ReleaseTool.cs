using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Retypo.Updates;

/// <summary>
/// Release signing for the developer:
///   --release-keygen          makes the signing key in %USERPROFILE%\.retypo-signing (once)
///   --release-sign DIR VER    writes retypo-release.txt + .sig for Retypo.exe / RetypoSetup.exe in DIR
/// </summary>
internal static class ReleaseTool
{
    public static string KeyPath => Environment.GetEnvironmentVariable("RETYPO_SIGNING_KEY") is { Length: > 0 } p
        ? p
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".retypo-signing", "release-key.json");

    private sealed class KeyFile
    {
        public string Curve { get; set; } = "P-256";
        public string D { get; set; } = "";
        public string X { get; set; } = "";
        public string Y { get; set; } = "";
    }

    public static int KeyGen()
    {
        if (File.Exists(KeyPath))
        {
            Console.WriteLine("Key already exists: " + KeyPath);
            PrintPublic(Load());
            return 0;
        }
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(true);
        var key = new KeyFile { D = Convert.ToBase64String(p.D!), X = Convert.ToBase64String(p.Q.X!), Y = Convert.ToBase64String(p.Q.Y!) };
        Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
        File.WriteAllText(KeyPath, JsonSerializer.Serialize(key, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Private key written to " + KeyPath + " — back it up, never commit it.");
        PrintPublic(key);
        return 0;
    }

    private static KeyFile Load() => JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(KeyPath))!;

    private static void PrintPublic(KeyFile k)
    {
        Console.WriteLine("PublicX = \"" + k.X + "\"");
        Console.WriteLine("PublicY = \"" + k.Y + "\"");
    }

    public static int Sign(string dir, string version)
    {
        var k = Load();
        var m = new ReleaseManifest { Version = ReleaseManifest.Norm(Version.Parse(version)) };
        foreach (var name in new[] { ReleaseManifest.AppExe, ReleaseManifest.SetupExe })
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) { Console.WriteLine("missing " + path); return 1; }
            m.Files.Add(new ReleaseFile { Name = name, Size = new FileInfo(path).Length, Sha256 = ReleaseManifest.Sha256OfFile(path) });
        }
        var bytes = Encoding.UTF8.GetBytes(m.Format());
        using var ec = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = Convert.FromBase64String(k.D),
            Q = new ECPoint { X = Convert.FromBase64String(k.X), Y = Convert.FromBase64String(k.Y) },
        });
        var sig = ec.SignData(bytes, HashAlgorithmName.SHA256);
        File.WriteAllBytes(Path.Combine(dir, ReleaseManifest.ManifestName), bytes);
        File.WriteAllText(Path.Combine(dir, ReleaseManifest.SignatureName), Convert.ToBase64String(sig));

        // Check with the public key built into the app, exactly as users will.
        var check = ReleaseManifest.Verify(bytes, Encoding.ASCII.GetBytes(Convert.ToBase64String(sig)));
        Console.WriteLine($"signed {check.Version} ({check.Files.Count} files), verified with the built-in public key");
        return 0;
    }

    /// <summary>--release-tests: signature checks must accept the real thing and reject every kind of tampering.</summary>
    public static int Tests()
    {
        int fails = 0;
        void Check(string name, bool ok) { Console.WriteLine((ok ? "[OK] " : "[FAIL] ") + name); if (!ok) fails++; }
        bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } catch (FormatException) { return true; } }

        var k = Load();
        using var ec = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, D = Convert.FromBase64String(k.D),
            Q = new ECPoint { X = Convert.FromBase64String(k.X), Y = Convert.FromBase64String(k.Y) },
        });
        byte[] Sig(byte[] data) => Encoding.ASCII.GetBytes(Convert.ToBase64String(ec.SignData(data, HashAlgorithmName.SHA256)));
        var text = "retypo-release 1\nversion 2.5.0\nfile Retypo.exe 100 " + new string('a', 64) + "\nfile RetypoSetup.exe 50 " + new string('b', 64) + "\n";
        var bytes = Encoding.UTF8.GetBytes(text);
        var sig = Sig(bytes);

        var m = ReleaseManifest.Verify(bytes, sig);
        Check("valid manifest verifies", m.Version == new Version(2, 5, 0) && m.Files.Count == 2);
        var tampered = (byte[])bytes.Clone();
        tampered[30] ^= 1;
        Check("changed byte is rejected", Throws(() => ReleaseManifest.Verify(tampered, sig)));
        Check("garbage signature is rejected", Throws(() => ReleaseManifest.Verify(bytes, Encoding.ASCII.GetBytes("AAAA"))));
        using (var other = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            Check("signature from another key is rejected",
                Throws(() => ReleaseManifest.Verify(bytes, Encoding.ASCII.GetBytes(Convert.ToBase64String(other.SignData(bytes, HashAlgorithmName.SHA256))))));
        var evil = Encoding.UTF8.GetBytes(text + "file ..\\..\\Windows\\evil.dll 10 " + new string('c', 64) + "\n");
        Check("unknown or path-like file names are ignored", ReleaseManifest.Verify(evil, Sig(evil)).Files.Count == 2);
        var noExe = Encoding.UTF8.GetBytes("retypo-release 1\nversion 9.9.9\n");
        Check("manifest without Retypo.exe is rejected", Throws(() => ReleaseManifest.Verify(noExe, Sig(noExe))));
        var badHash = Encoding.UTF8.GetBytes("retypo-release 1\nversion 2.5.0\nfile Retypo.exe 100 xyz\n");
        Check("bad hash is rejected", Throws(() => ReleaseManifest.Verify(badHash, Sig(badHash))));
        Check("2.4 == 2.4.0.0", ReleaseManifest.Norm(new Version(2, 4)) == ReleaseManifest.Norm(new Version(2, 4, 0, 0)));
        Check("2.10.0 > 2.9.1", ReleaseManifest.Norm(new Version(2, 10, 0)) > ReleaseManifest.Norm(new Version(2, 9, 1)));

        var tmp = Path.GetTempFileName();
        File.WriteAllText(tmp, "hello");
        var f = new ReleaseFile { Name = "Retypo.exe", Size = 5, Sha256 = ReleaseManifest.Sha256OfFile(tmp) };
        Check("file check passes for the right file", !Throws(() => ReleaseManifest.CheckFile(f, tmp)));
        File.WriteAllText(tmp, "hellO");
        Check("file check fails for a changed file", Throws(() => ReleaseManifest.CheckFile(f, tmp)));
        File.Delete(tmp);
        Check("plain http is refused", !ReleaseManifest.IsAllowedUrl("http://example.com/x") && ReleaseManifest.IsAllowedUrl("https://github.com/x"));

        Console.WriteLine($"release: {(fails == 0 ? "all passed" : fails + " failed")}");
        return fails == 0 ? 0 : 1;
    }
}
