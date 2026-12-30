using System.Text;
using WxKit.Interop;

namespace WxKit;

public unsafe partial class KeyEventArgs {
	/// <summary>
	/// The character typed in a CharTyped event, or null for a key that types none, such as an arrow key.
	/// In a KeyDown or KeyUp event it's the key's own character, whatever Shift and Caps Lock are, such as A for the A key.
	/// Wraps GetUnicodeChar.
	/// </summary>
	public Rune? Character => WxKitNative.KeyEventGetUnicodeChar(Handle) is uint value and not 0 && Rune.TryCreate(value, out Rune character) ? character : null;
}
