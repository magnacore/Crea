using System.ComponentModel;
using System.Diagnostics;

namespace Crea.Platform.Tests;

/// <summary>Secret attributes as one name, for keyrings that find secrets by name.</summary>
public sealed class SecretNameTests
{
    [Fact]
    public void TheSameAttributesGiveTheSameNameInAnyOrder()
    {
        Dictionary<string, string> one = new() { ["crea-plugin"] = "gnome-keyring", ["application"] = "crea", ["crea-key"] = "subscription:abc" };
        Dictionary<string, string> two = new() { ["application"] = "crea", ["crea-key"] = "subscription:abc", ["crea-plugin"] = "gnome-keyring" };

        Assert.Equal("application=crea;crea-key=subscription%3Aabc;crea-plugin=gnome-keyring", SecretName.Of(one));
        Assert.Equal(SecretName.Of(one), SecretName.Of(two));
    }

    [Fact]
    public void SeparatorsInValuesCannotMakeTwoSetsCollide()
    {
        Dictionary<string, string> joined = new() { ["a"] = "1;b=2" };
        Dictionary<string, string> split = new() { ["a"] = "1", ["b"] = "2" };

        Assert.NotEqual(SecretName.Of(joined), SecretName.Of(split));
    }
}

/// <summary>Secrets in the Windows Credential Manager.</summary>
public sealed class WindowsCredentialStorageTests
{
    private static readonly Dictionary<string, string> Attributes = new() { ["application"] = "crea", ["crea-key"] = "k" };

    [Fact]
    public async Task ASecretIsAGenericCredentialNamedAfterItsAttributes()
    {
        FakeCredentials credentials = new();
        WindowsCredentialStorage storage = new(credentials);

        Assert.True(await storage.StoreAsync("Crea subscription k", Attributes, "pä$$wörd", TestContext.Current.CancellationToken));

        (string comment, byte[] secret) = credentials.Stored["Crea:application=crea;crea-key=k"];
        Assert.Equal("Crea subscription k", comment);
        Assert.Equal("pä$$wörd", await storage.LookupAsync(Attributes, TestContext.Current.CancellationToken));
        Assert.Equal("pä$$wörd"u8.ToArray(), secret); // UTF-8

        await storage.DeleteAsync(Attributes, TestContext.Current.CancellationToken);
        Assert.Empty(credentials.Stored);
        Assert.Null(await storage.LookupAsync(Attributes, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ASecretTooLargeForCredentialManagerIsRefused()
    {
        FakeCredentials credentials = new();
        WindowsCredentialStorage storage = new(credentials);

        Assert.True(await storage.StoreAsync("l", Attributes, new string('x', WindowsCredentialStorage.MaxSecretBytes), TestContext.Current.CancellationToken));
        Assert.False(await storage.StoreAsync("l", Attributes, new string('x', WindowsCredentialStorage.MaxSecretBytes + 1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheRealCredentialManagerKeepsAndForgetsASecret()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Credential Manager exists only on Windows (CI's Windows job runs this).");
        WindowsCredentialStorage storage = new(new Win32Credentials());
        Dictionary<string, string> attributes = new() { ["application"] = "crea-tests", ["id"] = Guid.NewGuid().ToString() };
        try
        {
            Assert.True(await storage.StoreAsync("Crea test", attributes, "first", TestContext.Current.CancellationToken));
            Assert.True(await storage.StoreAsync("Crea test", attributes, "second", TestContext.Current.CancellationToken)); // replaces
            Assert.Equal("second", await storage.LookupAsync(attributes, TestContext.Current.CancellationToken));
        }
        finally
        {
            await storage.DeleteAsync(attributes, TestContext.Current.CancellationToken);
        }

        Assert.Null(await storage.LookupAsync(attributes, TestContext.Current.CancellationToken));
        await storage.DeleteAsync(attributes, TestContext.Current.CancellationToken); // a missing one is no error
    }

    private sealed class FakeCredentials : IWindowsCredentials
    {
        public Dictionary<string, (string Comment, byte[] Secret)> Stored { get; } = [];

        public byte[]? Read(string target) => Stored.TryGetValue(target, out (string Comment, byte[] Secret) entry) ? entry.Secret : null;

        public bool Write(string target, string comment, byte[] secret)
        {
            Stored[target] = (comment, secret);
            return true;
        }

        public void Delete(string target) => Stored.Remove(target);
    }
}

/// <summary>Secrets in the macOS Keychain.</summary>
public sealed class MacKeychainStorageTests
{
    private static readonly Dictionary<string, string> Attributes = new() { ["crea-plugin"] = "p", ["crea-key"] = "k" };

    [Fact]
    public async Task ASecretIsAGenericPasswordOfServiceCrea()
    {
        FakeKeychain keychain = new();
        MacKeychainStorage storage = new(keychain);

        Assert.True(await storage.StoreAsync("label", Attributes, "secret", TestContext.Current.CancellationToken));

        Assert.Equal(["Crea|crea-key=k;crea-plugin=p"], keychain.Stored.Keys);
        Assert.Equal("secret", await storage.LookupAsync(Attributes, TestContext.Current.CancellationToken));
        await storage.DeleteAsync(Attributes, TestContext.Current.CancellationToken);
        Assert.Null(await storage.LookupAsync(Attributes, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheRealKeychainKeepsAndForgetsASecret()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The Keychain exists only on macOS (CI's macOS job runs this).");
        MacKeychainStorage storage = new(new SecurityFrameworkKeychain());
        Dictionary<string, string> attributes = new() { ["application"] = "crea-tests", ["id"] = Guid.NewGuid().ToString() };
        try
        {
            Assert.True(await storage.StoreAsync("Crea test", attributes, "first", TestContext.Current.CancellationToken));
            Assert.True(await storage.StoreAsync("Crea test", attributes, "second", TestContext.Current.CancellationToken)); // replaces
            Assert.Equal("second", await storage.LookupAsync(attributes, TestContext.Current.CancellationToken));
        }
        catch (KeychainException exception) when (exception.Status == KeychainException.InteractionNotAllowed)
        {
            Assert.Skip("The Keychain is locked and may not ask here (no user session).");
        }
        finally
        {
            try
            {
                await storage.DeleteAsync(attributes, TestContext.Current.CancellationToken);
            }
            catch (KeychainException exception) when (exception.Status == KeychainException.InteractionNotAllowed)
            {
            }
        }

        Assert.Null(await storage.LookupAsync(attributes, TestContext.Current.CancellationToken));
    }

    private sealed class FakeKeychain : IMacKeychain
    {
        public Dictionary<string, byte[]> Stored { get; } = [];

        public byte[]? Find(string service, string account) => Stored.GetValueOrDefault(service + "|" + account);

        public bool Save(string service, string account, byte[] secret)
        {
            Stored[service + "|" + account] = secret;
            return true;
        }

        public void Delete(string service, string account) => Stored.Remove(service + "|" + account);
    }
}

/// <summary>Notifications on macOS through osascript.</summary>
public sealed class MacNotifierTests
{
    [Fact]
    public void TitleAndTextAreArgumentsNeverScript()
    {
        ProcessStartInfo start = MacNotifier.Command("Feed \" & do shell script \"rm -rf ~\" & \"", "Daily News");

        Assert.Equal("/usr/bin/osascript", start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal(["-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", "Feed \" & do shell script \"rm -rf ~\" & \"", "Daily News"], start.ArgumentList);
    }

    [Fact]
    public async Task EachNotificationIsNewAndAMissingOsascriptIsNoFailure()
    {
        List<ProcessStartInfo> started = [];
        MacNotifier notifier = new(start =>
        {
            started.Add(start);
            return Task.FromResult(0);
        });

        Assert.Equal(1u, await notifier.NotifyAsync("Feed Updates", "A", 0));
        Assert.Equal(2u, await notifier.NotifyAsync("Feed Updates", "A\nB", 1)); // macOS cannot replace: a new one
        Assert.Equal(2, started.Count);

        MacNotifier broken = new(static _ => throw new Win32Exception("no osascript"));
        Assert.Equal(1u, await broken.NotifyAsync("t", "b", 0));
    }
}

/// <summary>Which notifications and keyring each system gets.</summary>
public sealed class DesktopServicesTests
{
    [Fact]
    public void EachSystemGetsItsOwnKeyring()
    {
        Assert.IsType<WindowsCredentialStorage>(DesktopServices.CreateSecretStorage(OperatingSystemKind.Windows, out IDisposable? windowsOwned));
        Assert.Null(windowsOwned);
        Assert.IsType<MacKeychainStorage>(DesktopServices.CreateSecretStorage(OperatingSystemKind.MacOs, out IDisposable? macOwned));
        Assert.Null(macOwned);
    }

    [Fact]
    public void NotificationsAreThereWhereCreaHasThem()
    {
        Assert.IsType<MacNotifier>(DesktopServices.CreateNotifier(OperatingSystemKind.MacOs));
        Assert.Null(DesktopServices.CreateNotifier(OperatingSystemKind.Windows));
    }
}
