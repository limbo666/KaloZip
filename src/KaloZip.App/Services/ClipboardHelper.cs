using System.Runtime.InteropServices;
using System.Windows;

namespace KaloZip.App.Services;

/// <summary>
/// Safe wrapper around WPF's <see cref="Clipboard"/> that retries briefly when another
/// process temporarily holds the Windows clipboard open (CLIPBRD_E_CANT_OPEN / 0x800401D0).
/// </summary>
public static class ClipboardHelper
{
    public static bool TrySetText(string text)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (ExternalException)
            {
                if (attempt < 5)
                {
                    Thread.Sleep(25);
                }
            }
        }

        return false;
    }
}
