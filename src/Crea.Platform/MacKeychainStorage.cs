using System.Runtime.InteropServices;
using System.Text;

namespace Crea.Platform;

/// <summary>The Keychain calls <see cref="MacKeychainStorage"/> needs, so its logic is testable anywhere.</summary>
public interface IMacKeychain
{
    /// <summary>A generic password's bytes.</summary>
    /// <param name="service">The service.</param>
    /// <param name="account">The account.</param>
    /// <returns>The bytes, or null when there is none.</returns>
    byte[]? Find(string service, string account);

    /// <summary>Adds a generic password, or replaces the one for that service and account.</summary>
    /// <param name="service">The service.</param>
    /// <param name="account">The account.</param>
    /// <param name="secret">The bytes.</param>
    /// <returns>Whether it was stored.</returns>
    bool Save(string service, string account, byte[] secret);

    /// <summary>Deletes a generic password; a missing one is not an error.</summary>
    /// <param name="service">The service.</param>
    /// <param name="account">The account.</param>
    void Delete(string service, string account);
}

/// <summary>
/// Secrets in the macOS Keychain (liferea's keyring plugin used libsecret, which macOS lacks): one
/// generic password per set of attributes, service <c>Crea</c>, account <see cref="SecretName"/>,
/// the secret as UTF-8. The label is the service name, as the Keychain's simple API gives it.
/// </summary>
/// <param name="keychain">The Keychain (<see cref="SecurityFrameworkKeychain"/> on macOS).</param>
public sealed class MacKeychainStorage(IMacKeychain keychain) : ISecretStorage
{
    /// <summary>The service every Crea secret is stored under.</summary>
    public const string Service = "Crea";

    /// <inheritdoc />
    public Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(keychain.Find(Service, SecretName.Of(attributes)) is byte[] secret ? Encoding.UTF8.GetString(secret) : null);
    }

    /// <inheritdoc />
    public Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(keychain.Save(Service, SecretName.Of(attributes), Encoding.UTF8.GetBytes(secret)));
    }

    /// <inheritdoc />
    public Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        keychain.Delete(Service, SecretName.Of(attributes));
        return Task.CompletedTask;
    }
}

/// <summary>A Keychain call that failed, with its OSStatus.</summary>
/// <param name="status">The OSStatus.</param>
public sealed class KeychainException(int status) : IOException($"The Keychain refused (OSStatus {status}).")
{
    /// <summary>errSecInteractionNotAllowed: the Keychain is locked and may not ask (no user session).</summary>
    public const int InteractionNotAllowed = -25308;

    /// <summary>The OSStatus.</summary>
    public int Status { get; } = status;
}

/// <summary>
/// The default Keychain through Security.framework's generic password calls
/// (SecKeychainFindGenericPassword and friends): plain strings, no CoreFoundation dictionaries.
/// </summary>
public sealed partial class SecurityFrameworkKeychain : IMacKeychain
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int ItemNotFound = -25300; // errSecItemNotFound
    private const int DuplicateItem = -25299; // errSecDuplicateItem

    /// <inheritdoc />
    public byte[]? Find(string service, string account)
    {
        byte[] serviceName = Encoding.UTF8.GetBytes(service);
        byte[] accountName = Encoding.UTF8.GetBytes(account);
        int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)serviceName.Length, serviceName, (uint)accountName.Length, accountName, out uint length, out IntPtr data, out IntPtr item);
        if (status == ItemNotFound)
        {
            return null;
        }

        if (status != 0)
        {
            throw new KeychainException(status);
        }

        try
        {
            byte[] secret = new byte[length];
            Marshal.Copy(data, secret, 0, (int)length);
            return secret;
        }
        finally
        {
            _ = SecKeychainItemFreeContent(IntPtr.Zero, data);
            Release(item);
        }
    }

    /// <inheritdoc />
    public bool Save(string service, string account, byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        byte[] serviceName = Encoding.UTF8.GetBytes(service);
        byte[] accountName = Encoding.UTF8.GetBytes(account);
        int status = SecKeychainAddGenericPassword(IntPtr.Zero, (uint)serviceName.Length, serviceName, (uint)accountName.Length, accountName, (uint)secret.Length, secret, out IntPtr added);
        if (status == 0)
        {
            Release(added);
            return true;
        }

        if (status != DuplicateItem)
        {
            throw new KeychainException(status);
        }

        // Already there: replace its data.
        status = FindItem(serviceName, accountName, out IntPtr item);
        if (status != 0)
        {
            throw new KeychainException(status);
        }

        try
        {
            status = SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)secret.Length, secret);
            return status == 0 ? true : throw new KeychainException(status);
        }
        finally
        {
            Release(item);
        }
    }

    /// <inheritdoc />
    public void Delete(string service, string account)
    {
        byte[] serviceName = Encoding.UTF8.GetBytes(service);
        byte[] accountName = Encoding.UTF8.GetBytes(account);
        int status = FindItem(serviceName, accountName, out IntPtr item);
        if (status == ItemNotFound)
        {
            return;
        }

        if (status != 0)
        {
            throw new KeychainException(status);
        }

        try
        {
            status = SecKeychainItemDelete(item);
            if (status != 0)
            {
                throw new KeychainException(status);
            }
        }
        finally
        {
            Release(item);
        }
    }

    /// <summary>Finds an item; the password bytes the call also returns are freed at once.</summary>
    private static int FindItem(byte[] serviceName, byte[] accountName, out IntPtr item)
    {
        int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)serviceName.Length, serviceName, (uint)accountName.Length, accountName, out uint _, out IntPtr data, out item);
        if (status == 0)
        {
            _ = SecKeychainItemFreeContent(IntPtr.Zero, data);
        }

        return status;
    }

    private static void Release(IntPtr reference)
    {
        if (reference != IntPtr.Zero)
        {
            CFRelease(reference);
        }
    }

    [LibraryImport(Security)]
    private static partial int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName, out uint passwordLength, out IntPtr passwordData, out IntPtr itemRef);

    [LibraryImport(Security)]
    private static partial int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName, uint passwordLength, byte[] passwordData, out IntPtr itemRef);

    [LibraryImport(Security)]
    private static partial int SecKeychainItemModifyAttributesAndData(IntPtr itemRef, IntPtr attrList, uint length, byte[] data);

    [LibraryImport(Security)]
    private static partial int SecKeychainItemDelete(IntPtr itemRef);

    [LibraryImport(Security)]
    private static partial int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(IntPtr reference);
}
