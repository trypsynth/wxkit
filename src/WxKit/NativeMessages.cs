using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WxKit.Interop;

namespace WxKit;

public unsafe partial class Window {
	/// <summary>
	/// Calls <paramref name="handler"/> each time <see cref="NativeHandle"/> gets
	/// <paramref name="message"/>, such as WM_GETOBJECT, before the control does, until what this
	/// returns is disposed. It's for what neither wxWidgets nor WxKit offers, and only works on Windows.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Handlers of the same message run in the order they were added, until one sets
	/// <see cref="NativeMessageEventArgs.Handled"/>. The control then doesn't get the message, and its
	/// sender gets <see cref="NativeMessageEventArgs.Result"/>. They run before WxKit's own answer too,
	/// such as a <see cref="LiveRegion"/>'s to WM_GETOBJECT. WM_NCDESTROY can be watched but not
	/// handled, since the control and WxKit clean up then. An exception goes to
	/// <see cref="Application.UnhandledException"/>, and the message goes on as if its handler hadn't
	/// handled it. An <c>async</c> handler has to set <c>Handled</c> and <c>Result</c> before its first
	/// <c>await</c>.
	/// </para>
	/// <para>
	/// A handler runs synchronously on the GUI thread, while whoever sent the message waits. That is
	/// often Windows or the control itself, so a handler can run inside another call to WxKit, such as
	/// one that sets the control's text, before that call returns. It can run inside itself too, when it
	/// sends the window the message it handles, or does something that does. A handler added while a
	/// message is being handled runs from the next message on, including one sent before the first
	/// returns, and one removed meanwhile isn't called any more.
	/// </para>
	/// <para>
	/// Only messages sent to <see cref="NativeHandle"/> are seen, so not those of the edit control inside
	/// a <see cref="ComboBox"/>, nor a key that wxWidgets takes from the message queue first, such as a
	/// menu item's shortcut.
	/// </para>
	/// <para>
	/// Disposing the returned object removes the handler. It can be done more than once, inside the
	/// handler, and after the window is gone, on the GUI thread like everything else. An
	/// application that never removes the handler needn't keep the object, since the window does.
	/// </para>
	/// <para>
	/// wxWidgets recreates some controls to change what Windows can't, as it does a
	/// <see cref="BitmapComboBox"/> given its first bitmap. The new control has another
	/// <see cref="NativeHandle"/> and none of the handlers, which don't get the old one's WM_NCDESTROY
	/// either, so add them again after such a change.
	/// </para>
	/// </remarks>
	/// <example>
	/// <code>
	/// const int WmGetObject = 0x003D;
	/// const int UiaRootObjectId = -25;
	/// // Keeps the control's own UI Automation provider from screen readers, which then use MSAA.
	/// text.AddNativeMessageHandler(WmGetObject, (_, e) => {
	/// 	if ((int)e.LParam != UiaRootObjectId) return;
	/// 	e.Handled = true;
	/// 	e.Result = 0;
	/// });
	/// </code>
	/// </example>
	/// <exception cref="PlatformNotSupportedException">The system isn't Windows.</exception>
	[SupportedOSPlatform("windows")]
	public IDisposable AddNativeMessageHandler(int message, EventHandler<NativeMessageEventArgs> handler) {
		ArgumentNullException.ThrowIfNull(handler);
		if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Only Windows has window messages.");
		return new NativeMessageHandler(this, message, handler);
	}
}

/// <summary>A message a window got on Windows. See <see cref="Window.AddNativeMessageHandler"/>.</summary>
public sealed class NativeMessageEventArgs : EventArgs {
	internal NativeMessageEventArgs(int message, nint wParam, nint lParam) {
		Message = message;
		WParam = wParam;
		LParam = lParam;
	}

	/// <summary>The message's number, such as 0x003D for WM_GETOBJECT.</summary>
	public int Message { get; }

	/// <summary>The message's first parameter, whose meaning depends on the message.</summary>
	public nint WParam { get; }

	/// <summary>The message's second parameter, whose meaning depends on the message.</summary>
	public nint LParam { get; }

	/// <summary>
	/// Set to true to answer the message with <see cref="Result"/>, so that neither later handlers nor
	/// the control get it. WM_NCDESTROY goes on to them regardless.
	/// </summary>
	public bool Handled { get; set; }

	/// <summary>What the message's sender gets when <see cref="Handled"/> is true. It's ignored otherwise.</summary>
	public nint Result { get; set; }
}

internal sealed unsafe class NativeMessageHandler : IDisposable {
	private readonly Window _window;
	private readonly int _message;
	private readonly EventHandler<NativeMessageEventArgs> _handler;
	private WxkMessageHandler* _native;

	public NativeMessageHandler(Window window, int message, EventHandler<NativeMessageEventArgs> handler) {
		_window = window;
		_message = message;
		_handler = handler;
		WxkWindow* native = window.Native;
		GCHandle self = GCHandle.Alloc(this);
		_native = WxKitNative.WindowAddMessageHandler(native, (uint)message, &Dispatch, (void*)GCHandle.ToIntPtr(self), &Release);
		if (_native is not null) return;
		self.Free();
		throw new InvalidOperationException("Windows could not subclass the window.");
	}

	public void Dispose() {
		if (_native is null) return;
		Application.VerifyAccess();
		WxkMessageHandler* native = _native;
		_native = null;
		WxKitNative.MessageHandlerRemove(native);
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static byte Dispatch(void* userdata, nint wParam, nint lParam, nint* result) {
		NativeMessageHandler handler = (NativeMessageHandler)GCHandle.FromIntPtr((nint)userdata).Target!;
		NativeMessageEventArgs e = new(handler._message, wParam, lParam);
		try {
			handler._handler(handler._window, e);
		} catch (Exception error) {
			Application.ReportException(error);
			return 0;
		}
		if (!e.Handled) return 0;
		*result = e.Result;
		return 1;
	}

	// Runs once the handler is removed or its window is gone, after the last call.
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static void Release(void* userdata) {
		GCHandle self = GCHandle.FromIntPtr((nint)userdata);
		((NativeMessageHandler)self.Target!)._native = null;
		self.Free();
	}
}
