#nullable enable
using System;
using System.Text;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.ComponentModel;

namespace CodexMonitor
{
    public static class WindowsVault
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Cred
        {
            public uint Flags, Type;
            public string? Target, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int Size;
            public IntPtr Blob;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string? Alias, User;
        }
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Write(ref Cred credential, uint flags);
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Read(string target, uint type, uint flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Delete(string target, uint type, uint flags);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr ptr);

        public static string Key(string host, string port, string username)
        {
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(port) || string.IsNullOrWhiteSpace(username)) throw new ArgumentException();
            return "CodexMonitor/SSH/" + host.ToLowerInvariant() + ":" + port + "/" + username;
        }
        public static void Save(string key, string username, string password)
        {
            if (!key.StartsWith("CodexMonitor/SSH/", StringComparison.Ordinal) || password.Length < 1 || password.Length > 1200 || password.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException();
            var data = new Cred { Type = 1, Target = key, User = username, Comment = "Codex Monitor SSH", Persist = 2, Size = password.Length * 2, Blob = Marshal.StringToCoTaskMemUni(password) };
            try { if (!Write(ref data, 0)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(data.Blob); }
        }
        public static void Forget(string key)
        {
            if (!key.StartsWith("CodexMonitor/SSH/", StringComparison.Ordinal)) throw new ArgumentException();
            if (!Delete(key, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        public static bool Exists(string key)
        {
            if (!Read(key, 1, 0, out var ptr)) return false;
            CredFree(ptr);
            return true;
        }
        internal static byte[] Fetch(string key)
        {
            if (!key.StartsWith("CodexMonitor/SSH/", StringComparison.Ordinal) || !Read(key, 1, 0, out var ptr)) throw new UnauthorizedAccessException();
            try
            {
                var data = Marshal.PtrToStructure<Cred>(ptr);
                var chars = new byte[data.Size];
                try
                {
                    Marshal.Copy(data.Blob, chars, 0, data.Size);
                    return Encoding.Convert(Encoding.Unicode, Encoding.UTF8, chars);
                }
                finally { CryptographicOperations.ZeroMemory(chars); }
            }
            finally { CredFree(ptr); }
        }
    }
}
