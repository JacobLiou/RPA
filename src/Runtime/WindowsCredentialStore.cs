using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ActionSdk;

namespace Runtime;

public sealed class WindowsCredentialStore : ICredentialStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaxCredentialBlobBytes = 2560;

    public CredentialEntry Get(string target)
    {
        ValidateTarget(target);
        if (!CredRead(target, CredTypeGeneric, 0, out var credentialPtr))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound)
            {
                throw new CredentialStoreException(
                    "CREDENTIAL_NOT_FOUND",
                    $"Credential '{target}' was not found in Windows Credential Manager.",
                    new Win32Exception(error));
            }

            throw new CredentialStoreException(
                "CREDENTIAL_READ_ERROR",
                $"Unable to read credential '{target}': {new Win32Exception(error).Message}",
                new Win32Exception(error));
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPtr);
            var blob = new byte[checked((int)credential.CredentialBlobSize)];
            try
            {
                Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
                var password = Encoding.Unicode.GetString(blob);
                return new CredentialEntry(credential.UserName ?? string.Empty, new SecretString(password));
            }
            finally
            {
                Array.Clear(blob);
            }
        }
        finally
        {
            CredFree(credentialPtr);
        }
    }

    public void Set(string target, string userName, string password)
    {
        ValidateTarget(target);
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);

        var blob = Encoding.Unicode.GetBytes(password);
        if (blob.Length > MaxCredentialBlobBytes)
        {
            Array.Clear(blob);
            throw new CredentialStoreException(
                "CREDENTIAL_WRITE_ERROR",
                $"Credential password exceeds the Windows limit of {MaxCredentialBlobBytes} bytes.");
        }

        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = userName
            };

            if (!CredWrite(ref credential, 0))
            {
                var error = Marshal.GetLastWin32Error();
                throw new CredentialStoreException(
                    "CREDENTIAL_WRITE_ERROR",
                    $"Unable to save credential '{target}': {new Win32Exception(error).Message}",
                    new Win32Exception(error));
            }
        }
        finally
        {
            for (var i = 0; i < blob.Length; i++)
            {
                Marshal.WriteByte(blobPtr, i, 0);
            }

            Marshal.FreeHGlobal(blobPtr);
            Array.Clear(blob);
        }
    }

    public void Delete(string target)
    {
        ValidateTarget(target);
        if (CredDelete(target, CredTypeGeneric, 0))
        {
            return;
        }

        var error = Marshal.GetLastWin32Error();
        if (error == ErrorNotFound)
        {
            return;
        }

        throw new CredentialStoreException(
            "CREDENTIAL_DELETE_ERROR",
            $"Unable to delete credential '{target}': {new Win32Exception(error).Message}",
            new Win32Exception(error));
    }

    private static void ValidateTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new CredentialStoreException("CREDENTIAL_INVALID_TARGET", "Credential target cannot be empty.");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
