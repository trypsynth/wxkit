using System.Collections.Concurrent;
using WxKit.Interop;

namespace WxKit;

// wxWidgets objects and reference counts must be released on the GUI thread.
internal static unsafe class GuiThreadRelease {
	private static readonly ConcurrentQueue<(nint Native, Action<nint> Free)> Pending = new();
	private static readonly Action DrainPending = Drain;
	private static int _posted;

	internal static void Free(WxkObject* native) => Release((nint)native, FreeObject);

	internal static void Reset() {
		Pending.Clear();
		Volatile.Write(ref _posted, 0);
	}

	// Naming the caller's own function here would link its class into every application.
	internal static void Release(nint native, Action<nint> free) {
		if (Application.IsGuiThread) {
			free(native);
			return;
		}
		Pending.Enqueue((native, free));
		if (Interlocked.Exchange(ref _posted, 1) == 0 && !Application.TryPost(DrainPending)) {
			Pending.Clear();
			Volatile.Write(ref _posted, 0);
		}
	}

	// Cleared before draining, so anything queued later posts again or is drained here.
	private static void Drain() {
		Volatile.Write(ref _posted, 0);
		while (Pending.TryDequeue(out (nint Native, Action<nint> Free) item)) item.Free(item.Native);
	}

	private static void FreeObject(nint native) => WxKitNative.ObjectFree((WxkObject*)native);
}
