using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WxKit.Interop;

namespace WxKit.Tests;

[SupportedOSPlatform("windows")]
public class NativeMessageTests {
	private const int WmGetTextLength = 0x000E;
	private const int WmGetObject = 0x003D;
	private const int WmNcDestroy = 0x0082;
	private const int WmChar = 0x0102;
	private const int WmApp = 0x8000;
	private const nint UiaRootObjectId = -25;
	private const string OnlyWindows = "Only Windows has window messages.";

	[Fact]
	public Task AnswersAMessage() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		TextCtrl text = new(frame, "Hello");
		Assert.Equal(5, Win32.Send(text, WmGetTextLength));
		using (text.AddNativeMessageHandler(WmGetTextLength, (_, e) => {
			e.Result = -7;
			e.Handled = true;
		})) {
			Assert.Equal(-7, Win32.Send(text, WmGetTextLength));
		}
		Assert.Equal(5, Win32.Send(text, WmGetTextLength));
	});

	[Fact]
	public Task WatchesAMessageWithoutHandlingIt() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		TextCtrl text = new(frame);
		List<(object? Sender, int Message, nint WParam, nint LParam, string Text)> seen = [];
		text.AddNativeMessageHandler(WmChar, (sender, e) => {
			seen.Add((sender, e.Message, e.WParam, e.LParam, text.Value));
			Assert.True(Application.IsGuiThread);
			e.Result = 1;
		});
		text.AddNativeMessageHandler(WmApp, (_, e) => seen.Add((null, e.Message, e.WParam, e.LParam, text.Value)));
		Win32.TypeCharacter(text, 'a');
		Win32.TypeCharacter(text, 'b');
		Assert.Equal("ab", text.Value);
		Assert.Equal(0, Win32.Send(text, WmApp, nint.MinValue, -1));
		Assert.Equal([(text, WmChar, 'a', 1, ""), (text, WmChar, 'b', 1, "a"), (null, WmApp, nint.MinValue, -1, "ab")], seen);
	});

	[Fact]
	public Task RunsHandlersInOrderUntilOneHandles() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		List<string> calls = [];
		bool handle = true;
		panel.AddNativeMessageHandler(WmApp, (_, _) => calls.Add("first"));
		panel.AddNativeMessageHandler(WmApp, (_, e) => {
			calls.Add("second");
			e.Handled = handle;
			e.Result = 2;
		});
		panel.AddNativeMessageHandler(WmApp, (_, e) => {
			calls.Add("third");
			Assert.False(e.Handled);
			e.Handled = true;
			e.Result = 3;
		});
		Assert.Equal(2, Win32.Send(panel, WmApp));
		Assert.Equal(["first", "second"], calls);
		calls.Clear();
		handle = false;
		Assert.Equal(3, Win32.Send(panel, WmApp));
		Assert.Equal(["first", "second", "third"], calls);
	});

	[Fact]
	public Task RemovesAHandlerTwiceInsideItselfAndOnceTheWindowIsGone() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		int calls = 0;
		IDisposable? registration = null;
		registration = panel.AddNativeMessageHandler(WmApp, (_, e) => {
			calls++;
			registration!.Dispose();
			registration.Dispose();
			// It still answers the message it was removed in.
			e.Handled = true;
			e.Result = 1;
		});
		IDisposable kept = panel.AddNativeMessageHandler(WmApp + 1, (_, _) => calls++);
		Assert.Equal(1, Win32.Send(panel, WmApp));
		Assert.Equal(0, Win32.Send(panel, WmApp));
		registration.Dispose();
		Assert.Equal(1, calls);
		panel.Destroy();
		kept.Dispose();
		kept.Dispose();
		registration.Dispose();
		Assert.Throws<ObjectDisposedException>(() => panel.AddNativeMessageHandler(WmApp, (_, _) => { }));
	});

	[Fact]
	public Task CallsAHandlerAddedInsideAnotherFromTheNextMessage() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		List<string> calls = [];
		panel.AddNativeMessageHandler(WmApp, (_, e) => {
			calls.Add($"outer {e.WParam}");
			if (e.WParam != 1) return;
			panel.AddNativeMessageHandler(WmApp, (_, e) => calls.Add($"added {e.WParam}"));
			// A message sent now is a later one than the one being handled.
			Win32.Send(panel, WmApp, 2);
		});
		Win32.Send(panel, WmApp, 1);
		Assert.Equal(["outer 1", "outer 2", "added 2"], calls);
		calls.Clear();
		Win32.Send(panel, WmApp, 3);
		Assert.Equal(["outer 3", "added 3"], calls);
	});

	[Fact]
	public Task NeverCallsAHandlerRemovedInsideAnother() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		List<string> calls = [];
		IDisposable? removed = null;
		panel.AddNativeMessageHandler(WmApp, (_, e) => {
			calls.Add($"first {e.WParam}");
			if (e.WParam == 1) Win32.Send(panel, WmApp, 2);
			else removed!.Dispose();
		});
		removed = panel.AddNativeMessageHandler(WmApp, (_, e) => calls.Add($"removed {e.WParam}"));
		panel.AddNativeMessageHandler(WmApp, (_, e) => calls.Add($"last {e.WParam}"));
		Win32.Send(panel, WmApp, 1);
		Assert.Equal(["first 1", "first 2", "last 2", "last 1"], calls);
	});

	[Fact]
	public Task AnswersAMessageSentWhileHandlingTheSameOne() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		TextCtrl text = new(frame, "Hello");
		int depth = 0;
		text.AddNativeMessageHandler(WmGetTextLength, (_, e) => {
			if (++depth < 3) {
				e.Result = Win32.Send(text, WmGetTextLength) + 100;
				e.Handled = true;
			}
			depth--;
		});
		Assert.Equal(205, Win32.Send(text, WmGetTextLength));
		Assert.Equal(0, depth);
	});

	[Fact]
	public Task ReportsAnExceptionAndGivesTheControlTheMessage() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		TextCtrl text = new(frame, "Hello");
		bool next = false;
		text.AddNativeMessageHandler(WmGetTextLength, (_, e) => {
			e.Handled = true;
			e.Result = 1;
			throw new InvalidOperationException("from a message");
		});
		text.AddNativeMessageHandler(WmGetTextLength, (_, _) => next = true);
		Assert.Equal(5, Win32.Send(text, WmGetTextLength));
		Assert.Equal("from a message", Assert.Single(Gui.TakeUnhandled()).Message);
		Assert.True(next);
	});

	[Fact]
	public Task WatchesTheLastMessageButCannotHandleIt() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		TextCtrl text = new(frame, "Hello", style: TextCtrlStyle.MultiLine | TextCtrlStyle.Rich2);
		nint handle = text.NativeHandle;
		List<(string, bool, nint)> calls = [];
		text.Disposed += (_, _) => calls.Add(("disposed", Win32.IsWindow(handle), 0));
		text.AddNativeMessageHandler(WmNcDestroy, (_, e) => {
			calls.Add(("first", Win32.IsWindow(handle), text.NativeHandle));
			e.Handled = true;
			e.Result = 1;
		});
		text.AddNativeMessageHandler(WmNcDestroy, (_, e) => {
			calls.Add(("second", Win32.IsWindow(handle), text.NativeHandle));
			e.Handled = true;
		});
		text.Destroy();
		Assert.Equal([("first", true, handle), ("second", true, handle), ("disposed", false, 0)], calls);
	});

	[Fact]
	public Task LetsAHandlerDestroyTheWindow() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		List<string> calls = [];
		panel.AddNativeMessageHandler(WmNcDestroy, (_, _) => calls.Add("last message"));
		panel.AddNativeMessageHandler(WmApp, (_, _) => {
			panel.Destroy();
			calls.Add("destroyed");
		});
		IDisposable next = panel.AddNativeMessageHandler(WmApp, (_, _) => calls.Add("next"));
		panel.AddNativeMessageHandler(WmNcDestroy, (_, _) => next.Dispose());
		Assert.Equal(0, Win32.Send(panel, WmApp));
		Assert.Equal(["last message", "destroyed"], calls);
		next.Dispose();
		Assert.True(panel.IsDisposed);
	});

	private static int _nativeCalls;

	[Fact]
	public unsafe Task CallsNetOnlyForTheMessagesAskedFor() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		Panel panel = new(frame);
		_nativeCalls = 0;
		WxkMessageHandler* handler = WxKitNative.WindowAddMessageHandler(panel.Native, WmApp, &CountCall, null, &CountRelease);
		Assert.True(handler is not null);
		// These send the window messages of their own.
		panel.Size = new Size(50, 40);
		panel.Label = "Panel";
		frame.Show();
		panel.Refresh();
		panel.Update();
		Win32.Send(panel, WmApp + 1);
		Assert.Equal(0, _nativeCalls);
		Win32.Send(panel, WmApp);
		Assert.Equal(1, _nativeCalls);
		WxKitNative.MessageHandlerRemove(handler);
		Assert.Equal(1001, _nativeCalls);
		Win32.Send(panel, WmApp);
		Assert.Equal(1001, _nativeCalls);
	});

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static unsafe byte CountCall(void* userdata, nint wParam, nint lParam, nint* result) {
		_nativeCalls++;
		return 0;
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static unsafe void CountRelease(void* userdata) => _nativeCalls += 1000;

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public Task RunsBeforeALiveRegionsOwnAnswer(bool addedFirst) => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		LiveRegion region = new(frame);
		if (!addedFirst) Assert.True(region.Prepare());
		int calls = 0;
		bool handle = true;
		IDisposable registration = region.AddNativeMessageHandler(WmGetObject, (_, e) => {
			if ((int)e.LParam != UiaRootObjectId) return;
			calls++;
			e.Handled = handle;
			e.Result = 0;
		});
		if (addedFirst) Assert.True(region.Prepare());
		Assert.Equal(0, Win32.Send(region, WmGetObject, 0, UiaRootObjectId));
		handle = false;
		Assert.NotEqual(0, Win32.Send(region, WmGetObject, 0, UiaRootObjectId));
		Assert.Equal(2, calls);
		registration.Dispose();
		Assert.NotEqual(0, Win32.Send(region, WmGetObject, 0, UiaRootObjectId));
		Assert.Equal(2, calls);
		Assert.True(region.Prepare());
		_ = region.Announce("Preset applied: Blog");
		region.Destroy();
	});

	[Fact]
	public Task LosesItsHandlersWhenTheControlIsRecreated() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		BitmapComboBox combo = new(frame);
		combo.Append("One");
		nint before = combo.NativeHandle;
		int calls = 0;
		IDisposable old = combo.AddNativeMessageHandler(WmApp, (_, _) => calls++);
		using Bitmap bitmap = new(16, 16);
		combo.SetItemBitmap(0, bitmap);
		Assert.NotEqual(before, combo.NativeHandle);
		Win32.Send(combo, WmApp);
		Assert.Equal(0, calls);
		IDisposable added = combo.AddNativeMessageHandler(WmApp, (_, _) => calls++);
		old.Dispose();
		Win32.Send(combo, WmApp);
		Assert.Equal(1, calls);
		added.Dispose();
		Win32.Send(combo, WmApp);
		Assert.Equal(1, calls);
	});

	[Fact]
	public Task LetsItsHandlersGoWithTheWindow() => Gui.WithFrame(frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		(WeakReference destroyed, WeakReference recreated) = AddAndDestroy(frame);
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		Assert.False(destroyed.IsAlive);
		Assert.False(recreated.IsAlive);
	});

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static (WeakReference, WeakReference) AddAndDestroy(Frame frame) {
		Panel panel = new(frame);
		object kept = new();
		panel.AddNativeMessageHandler(WmApp, (_, _) => GC.KeepAlive(kept));
		panel.Destroy();
		BitmapComboBox combo = new(frame);
		combo.Append("One");
		object keptByOld = new();
		combo.AddNativeMessageHandler(WmApp, (_, _) => GC.KeepAlive(keptByOld));
		using Bitmap bitmap = new(16, 16);
		combo.SetItemBitmap(0, bitmap);
		combo.Destroy();
		return (new WeakReference(kept), new WeakReference(keptByOld));
	}

	[Fact]
	public Task RefusesAnotherThread() => Gui.WithFrame(async frame => {
		Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyWindows);
		IDisposable registration = frame.AddNativeMessageHandler(WmApp, (_, _) => { });
		await Task.Run(() => {
			Assert.Throws<InvalidOperationException>(() => frame.AddNativeMessageHandler(WmApp, (_, _) => { }));
			Assert.Throws<InvalidOperationException>(registration.Dispose);
		});
		registration.Dispose();
	});

	[Fact]
	public Task IsOnlyOnWindows() => Gui.WithFrame(frame => {
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has window messages.");
		Assert.Throws<PlatformNotSupportedException>(() => frame.AddNativeMessageHandler(WmApp, (_, _) => { }));
	});
}
