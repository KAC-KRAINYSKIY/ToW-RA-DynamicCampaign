using System;
using System.Runtime.InteropServices;

namespace ToWDynamicCampaign
{
    internal static class DcProcessGuard
    {
        private const int TokenIntegrityLevel = 25;
        private const int SecurityMandatoryMediumRid = 0x2000;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int informationClass,
            IntPtr buffer, int bufferLength, out int returnLength);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        public static bool IsLowIntegrity()
        {
            IntPtr token = IntPtr.Zero;
            IntPtr info = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out token)) return false;
                int size;
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out size);
                if (size <= 0) return false;
                info = Marshal.AllocHGlobal(size);
                if (!GetTokenInformation(token, TokenIntegrityLevel, info, size, out size)) return false;
                IntPtr sid = Marshal.ReadIntPtr(info);
                if (sid == IntPtr.Zero) return false;
                int rid = Marshal.ReadInt32(sid, 8);
                return rid < SecurityMandatoryMediumRid;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (info != IntPtr.Zero) Marshal.FreeHGlobal(info);
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }
    }
}
