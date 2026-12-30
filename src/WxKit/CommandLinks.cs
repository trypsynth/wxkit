using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WxKit.Interop;

namespace WxKit;

internal abstract class CommandLink(Command command) {
	public Command Command => command;

	public abstract bool IsLive { get; }

	public abstract void Describe();

	public abstract void SetState(bool isEnabled, bool? isChecked);
}

internal sealed class MenuItemLink(Command command, MenuItem item) : CommandLink(command) {
	public MenuItem Item => item;

	public override bool IsLive => item.IsLive;

	public override void Describe() {
		if (item.Label != Command.Label) item.Label = Command.Label;
		if (Command.Help.Length > 0 || Command.Id == StandardId.Any) item.Help = Command.Help;
	}

	public override void SetState(bool isEnabled, bool? isChecked) {
		if (item.IsEnabled != isEnabled) item.IsEnabled = isEnabled;
		if (isChecked is bool check && item.IsChecked != check) item.IsChecked = check;
	}
}

// Links die with their window or menu, not their command, which can outlive many of them.
internal static unsafe class CommandLinks {
	private static readonly List<CommandLink> Links = [];
	private static bool _isListening;

	public static void Add(CommandLink link) {
		Links.Add(link);
		if (_isListening) return;
		_isListening = true;
		WxKitNative.AppSetIdleCallback(&OnIdle);
		Application.Ended += Links.Clear;
	}

	public static void Describe(Command command) {
		if (Links.Count == 0) return;
		foreach (CommandLink link in Links.FindAll(link => link.Command == command && link.IsLive)) link.Describe();
	}

	public static void Refresh(Command command) => Refresh(link => link.Command == command);

	public static void Refresh(Menu menu) => Refresh(link => link is MenuItemLink menuItem && menuItem.Item.Menu == menu);

	public static string StandardLabel(int id) => NativeString.Take(WxKitNative.StandardIdGetLabel(id));

	// CanExecute and IsChecked are the application's, which can add or remove links.
	private static void Refresh(Predicate<CommandLink>? applies) {
		for (int index = Links.Count - 1; index >= 0; index--) {
			if (index >= Links.Count) continue;
			CommandLink link = Links[index];
			if (!link.IsLive) {
				Links.RemoveAt(index);
				continue;
			}
			if (applies is not null && !applies(link)) continue;
			if (link.Command.TryGetState(out bool isEnabled, out bool? isChecked) && link.IsLive) link.SetState(isEnabled, isChecked);
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static void OnIdle(void* userdata) {
		try {
			Refresh((Predicate<CommandLink>?)null);
		} catch (Exception error) {
			Application.ReportException(error);
		}
	}
}
