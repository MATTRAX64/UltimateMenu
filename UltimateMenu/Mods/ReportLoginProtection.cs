using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace UltimateMenu
{
    internal static class ReportLoginProtection
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy,
            IntPtr reserved, IntPtr prompt, uint flags, out Blob output);

        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy,
            IntPtr reserved, IntPtr prompt, uint flags, out Blob output);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        internal static string Protect(string token) =>
            Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(token), true));

        internal static string Unprotect(string encrypted) =>
            Encoding.UTF8.GetString(Transform(Convert.FromBase64String(encrypted), false));

        static byte[] Transform(byte[] data, bool encrypt)
        {
            var input = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
            Blob output = default;
            try
            {
                Marshal.Copy(data, 0, input.Data, data.Length);
                var none = IntPtr.Zero;
                const uint uiForbidden = 1;
                bool success = encrypt
                    ? CryptProtectData(ref input, none, none, none, none, uiForbidden, out output)
                    : CryptUnprotectData(ref input, none, none, none, none, uiForbidden, out output);
                if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, result.Length);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
    }
}
