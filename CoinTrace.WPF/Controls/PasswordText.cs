using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Controls;

namespace CoinTrace.WPF.Controls;

public static class PasswordText
{
    /// <summary>The box's password as a char[] (never a string). The caller wipes it with <see cref="Modules.AppLock.Wipe"/>.</summary>
    public static char[] Read(PasswordBox box)
    {
        using SecureString secure = box.SecurePassword;
        IntPtr ptr = Marshal.SecureStringToGlobalAllocUnicode(secure);
        try
        {
            var chars = new char[secure.Length];
            Marshal.Copy(ptr, chars, 0, chars.Length);
            return chars;
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(ptr);
        }
    }
}
