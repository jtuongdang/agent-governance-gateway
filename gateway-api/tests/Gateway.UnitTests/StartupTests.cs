using Gateway.Domain;
using Gateway.Infrastructure;
using System.Security.Cryptography;
using Xunit;
namespace Gateway.UnitTests;

// Both checks read process-wide settings, so they share one class and never run in parallel.
public sealed class StartupTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("sentinel-").FullName;
    string Witness => Path.Combine(root, "witness");
    public StartupTests()
    {
        Directory.CreateDirectory(Witness);
        Environment.SetEnvironmentVariable("LAB_DIR", Witness);
        Environment.SetEnvironmentVariable("ORDERS_URL", "http://127.0.0.1:1");
    }
    public void Dispose()
    {
        if (!OperatingSystem.IsWindows() && Directory.Exists(Witness)) Lock(Witness, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(root, true);
        foreach (var name in new[] { "LAB_DIR", "ORDERS_URL", "SERVICE_PRIVATE" }) Environment.SetEnvironmentVariable(name, null);
    }
    static void Lock(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode);
    }
    // Root ignores file modes, and Windows has none.
    static bool ModesApply => !OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess;
    string Key(string text)
    {
        var path = Path.Combine(root, "service.pem");
        File.WriteAllText(path, text);
        Environment.SetEnvironmentVariable("SERVICE_PRIVATE", path);
        return path;
    }
    static string Refused() => Assert.Throws<InvalidOperationException>(() => new Orders()).ToString();
    static void Unavailable(Action check)
    {
        var fault = Assert.Throws<Fault>(check);
        Assert.Equal((503, "WITNESS_UNAVAILABLE"), (fault.Status, fault.Code));
    }

    [Fact]
    public void AcceptPrivateKey()
    {
        using var rsa = RSA.Create(2048);
        Key(rsa.ExportPkcs8PrivateKeyPem());
        _ = new Orders();
    }
    [Fact]
    public void RefuseMissingKey()
    {
        Environment.SetEnvironmentVariable("SERVICE_PRIVATE", Path.Combine(root, "absent.pem"));
        Assert.Contains("file not found", Refused());
    }
    [Fact]
    public void RefuseUnreadableKey()
    {
        if (!ModesApply) return;
        using var rsa = RSA.Create(2048);
        Lock(Key(rsa.ExportPkcs8PrivateKeyPem()), UnixFileMode.None);
        Assert.Contains("permission denied", Refused());
    }
    [Fact]
    public void RefuseKeyThatCannotSign()
    {
        using var rsa = RSA.Create(2048);
        foreach (var pem in new[] { rsa.ExportSubjectPublicKeyInfoPem(), "not a key", "" })
        {
            Key(pem);
            Assert.Contains("not a usable RSA private key", Refused());
        }
    }
    [Fact]
    public void NeverPrintKeyMaterial()
    {
        using var rsa = RSA.Create(2048);
        var pem = rsa.ExportPkcs8PrivateKeyPem();
        var secret = pem.Split('\n')[3];
        Key(pem.Replace("-----END", "?"));
        Assert.DoesNotContain(secret, Refused());
        // The key itself pasted where its path belongs.
        Environment.SetEnvironmentVariable("SERVICE_PRIVATE", pem);
        Assert.DoesNotContain(secret, Refused());
    }
    [Fact]
    public void AcceptWritableWitness()
    {
        Store.Healthy();
        Store.Ready();
        Assert.Empty(Directory.GetFileSystemEntries(Witness));
    }
    [Fact]
    public void ReportAlarm()
    {
        File.WriteAllText(Path.Combine(Witness, "broken"), "SEQ_GAP");
        Assert.Equal("LEDGER_BROKEN", Assert.Throws<Fault>(Store.Healthy).Code);
        Assert.Equal("LEDGER_BROKEN", Assert.Throws<Fault>(Store.Ready).Code);
    }
    [Fact]
    public void RefuseMissingWitness()
    {
        Directory.Delete(Witness);
        Unavailable(Store.Healthy);
        File.WriteAllText(Witness, "");
        Unavailable(Store.Healthy);
        File.Delete(Witness);
    }
    [Fact]
    public void RefuseLockedWitnessHidingAlarm()
    {
        if (!ModesApply) return;
        File.WriteAllText(Path.Combine(Witness, "broken"), "SEQ_GAP");
        Lock(Witness, UnixFileMode.None);
        Unavailable(Store.Healthy);
        Unavailable(Store.Ready);
    }
    [Fact]
    public void RefuseReadOnlyWitness()
    {
        if (!ModesApply) return;
        Lock(Witness, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Store.Healthy();
        Unavailable(Store.Ready);
    }
}
