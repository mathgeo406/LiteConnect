using System.Runtime.InteropServices;
using System.Text;

namespace LiteConnect.Core.Services;

/// <summary>
/// P/Invoke wrapper over the Windows Credential Manager (<c>advapi32.dll</c>)
/// for optionally storing and retrieving connection credentials in the OS vault (Phase 3).
/// </summary>
public static class WindowsCredentialManager
{
    private const uint CRED_TYPE_GENERIC = 1;
    private const uint CRED_PERSIST_LOCAL_MACHINE = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite([In] ref CREDENTIAL userCredential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    public static string BuildTargetName(Guid connectionId) => $"LiteConnect/{connectionId:N}";

    public static bool Save(string targetName, string username, string password)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        byte[] passwordBytes = Encoding.Unicode.GetBytes(password ?? string.Empty);
        IntPtr blob = Marshal.AllocHGlobal(passwordBytes.Length);
        try
        {
            Marshal.Copy(passwordBytes, 0, blob, passwordBytes.Length);
            var cred = new CREDENTIAL
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = targetName,
                UserName = username,
                CredentialBlob = blob,
                CredentialBlobSize = (uint)passwordBytes.Length,
                Persist = CRED_PERSIST_LOCAL_MACHINE,
                Comment = "LiteConnect saved connection credential"
            };

            return CredWrite(ref cred, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    public static (string Username, string Password)? Read(string targetName)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        if (!CredRead(targetName, CRED_TYPE_GENERIC, 0, out IntPtr credPtr) || credPtr == IntPtr.Zero)
            return null;

        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            string password = string.Empty;
            if (cred.CredentialBlob != IntPtr.Zero && cred.CredentialBlobSize > 0)
            {
                byte[] bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                password = Encoding.Unicode.GetString(bytes);
            }

            return (cred.UserName ?? string.Empty, password);
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    public static bool Delete(string targetName)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        return CredDelete(targetName, CRED_TYPE_GENERIC, 0);
    }
}
