using System.Runtime.InteropServices;
using System.Text;

namespace Crea.Platform;

/// <summary>
/// One name for a set of secret attributes, for keyrings that find secrets by a single name
/// (Windows Credential Manager's target, the macOS Keychain's account) instead of by attributes
/// as the Secret Service does: the attributes sorted by key, escaped, joined.
/// </summary>
public static class SecretName
{
    /// <summary>The name of a set of attributes; the same attributes always give the same name, different ones never do.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>The name, e.g. <c>application=crea;crea-key=subscription%3Aabc;crea-plugin=gnome-keyring</c>.</returns>
    public static string Of(IReadOnlyDictionary<string, string> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        return string.Join(';', attributes.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
    }
}

/// <summary>The Credential Manager calls <see cref="WindowsCredentialStorage"/> needs (advapi32), so its logic is testable anywhere.</summary>
public interface IWindowsCredentials
{
    /// <summary>A generic credential's secret.</summary>
    /// <param name="target">The target name.</param>
    /// <returns>The bytes, or null when there is none.</returns>
    byte[]? Read(string target);

    /// <summary>Creates or replaces a generic credential.</summary>
    /// <param name="target">The target name.</param>
    /// <param name="comment">What Credential Manager shows.</param>
    /// <param name="secret">The secret's bytes.</param>
    /// <returns>Whether it was written.</returns>
    bool Write(string target, string comment, byte[] secret);

    /// <summary>Deletes a generic credential; a missing one is not an error.</summary>
    /// <param name="target">The target name.</param>
    void Delete(string target);
}

/// <summary>
/// Secrets in the Windows Credential Manager (liferea's keyring plugin used libsecret, which Windows
/// lacks): one generic credential per set of attributes, its target <c>Crea:</c> plus
/// <see cref="SecretName"/>, the secret as UTF-8. Credential Manager holds at most 2560 bytes.
/// </summary>
/// <param name="credentials">Credential Manager (<see cref="Win32Credentials"/> on Windows).</param>
public sealed class WindowsCredentialStorage(IWindowsCredentials credentials) : ISecretStorage
{
    /// <summary>The largest secret Credential Manager keeps (CRED_MAX_CREDENTIAL_BLOB_SIZE).</summary>
    public const int MaxSecretBytes = 5 * 512;

    /// <summary>The target of a set of attributes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>The target name.</returns>
    public static string TargetOf(IReadOnlyDictionary<string, string> attributes) => "Crea:" + SecretName.Of(attributes);

    /// <inheritdoc />
    public Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(credentials.Read(TargetOf(attributes)) is byte[] secret ? Encoding.UTF8.GetString(secret) : null);
    }

    /// <inheritdoc />
    public Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = Encoding.UTF8.GetBytes(secret);
        return Task.FromResult(bytes.Length <= MaxSecretBytes && credentials.Write(TargetOf(attributes), label, bytes));
    }

    /// <inheritdoc />
    public Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        credentials.Delete(TargetOf(attributes));
        return Task.CompletedTask;
    }
}

/// <summary>Credential Manager through advapi32 (CredReadW, CredWriteW, CredDeleteW): generic credentials, kept on this machine for this user.</summary>
public sealed partial class Win32Credentials : IWindowsCredentials
{
    private const uint GenericType = 1; // CRED_TYPE_GENERIC
    private const uint PersistLocalMachine = 2; // CRED_PERSIST_LOCAL_MACHINE
    private const int NotFound = 1168; // ERROR_NOT_FOUND

    /// <inheritdoc />
    public unsafe byte[]? Read(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!CredRead(target, GenericType, 0, out IntPtr found))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == NotFound ? null : throw new IOException($"Credential Manager could not read a credential (error {error}).");
        }

        try
        {
            Credential* credential = (Credential*)found;
            return new ReadOnlySpan<byte>((void*)credential->CredentialBlob, checked((int)credential->CredentialBlobSize)).ToArray();
        }
        finally
        {
            CredFree(found);
        }
    }

    /// <inheritdoc />
    public unsafe bool Write(string target, string comment, byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(comment);
        ArgumentNullException.ThrowIfNull(secret);
        IntPtr targetText = Marshal.StringToHGlobalUni(target);
        IntPtr commentText = Marshal.StringToHGlobalUni(comment);
        IntPtr userText = Marshal.StringToHGlobalUni("Crea");
        IntPtr blob = Marshal.AllocHGlobal(Math.Max(1, secret.Length));
        try
        {
            secret.CopyTo(new Span<byte>((void*)blob, secret.Length));
            Credential credential = new()
            {
                Type = GenericType,
                TargetName = targetText,
                Comment = commentText,
                CredentialBlobSize = (uint)secret.Length,
                CredentialBlob = blob,
                Persist = PersistLocalMachine,
                UserName = userText,
            };
            return CredWrite(&credential, 0);
        }
        finally
        {
            new Span<byte>((void*)blob, secret.Length).Clear(); // the secret does not outlive the call
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(userText);
            Marshal.FreeHGlobal(commentText);
            Marshal.FreeHGlobal(targetText);
        }
    }

    /// <inheritdoc />
    public void Delete(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!CredDelete(target, GenericType, 0) && Marshal.GetLastPInvokeError() is int error && error != NotFound)
        {
            throw new IOException($"Credential Manager could not delete a credential (error {error}).");
        }
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static partial void CredFree(IntPtr buffer);

    /// <summary>CREDENTIALW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }
}
