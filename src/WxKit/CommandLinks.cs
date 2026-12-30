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

internal sealed class ToolLink(Command command, ToolBarTool tool) : CommandLink(command) {
	private Bitmap? _bitmap = command.Bitmap;

	public override bool IsLive => !tool.IsDisposed;

	public override void Describe() {
		tool.ShortHelp = ToolTipOf(Command);
		tool.LongHelp = Command.Help;
		if (_bitmap == Command.Bitmap) return;
		_bitmap = Command.Bitmap;
		using Bitmap? standard = _bitmap is null ? StandardBitmap(Command.Id) : null;
		if ((_bitmap ?? standard) is Bitmap bitmap) tool.NormalBitmap = bitmap;
	}

	public override void SetState(bool isEnabled, bool? isChecked) {
		if (tool.IsEnabled != isEnabled) tool.IsEnabled = isEnabled;
		if (isChecked is bool check && tool.IsToggled != check) tool.IsToggled = check;
	}

	public static string LabelOf(Command command) => CommandLabel.Plain(command.Label);

	public static string ToolTipOf(Command command) {
		string label = LabelOf(command);
		string shortcut = CommandLabel.Shortcut(command.Label);
		return shortcut.Length > 0 ? $"{label} ({shortcut})" : label;
	}

	public static Bitmap? StandardBitmap(int id) => ArtOf(id) is ArtId art ? ArtProvider.GetBitmap(art, ArtClient.ToolBar) : null;

	private static ArtId? ArtOf(int id) => id switch {
		StandardId.New => ArtId.New,
		StandardId.Open => ArtId.FileOpen,
		StandardId.Save => ArtId.FileSave,
		StandardId.SaveAs => ArtId.FileSaveAs,
		StandardId.Print => ArtId.Print,
		StandardId.Close => ArtId.Close,
		StandardId.Exit => ArtId.Quit,
		StandardId.Undo => ArtId.Undo,
		StandardId.Redo => ArtId.Redo,
		StandardId.Cut => ArtId.Cut,
		StandardId.Copy => ArtId.Copy,
		StandardId.Paste => ArtId.Paste,
		StandardId.Delete => ArtId.Delete,
		StandardId.Find => ArtId.Find,
		StandardId.Replace => ArtId.FindAndReplace,
		StandardId.Refresh => ArtId.Refresh,
		StandardId.Stop => ArtId.Stop,
		StandardId.Help => ArtId.Help,
		StandardId.Backward => ArtId.GoBack,
		StandardId.Forward => ArtId.GoForward,
		StandardId.Up => ArtId.GoUp,
		StandardId.Down => ArtId.GoDown,
		StandardId.Home => ArtId.GoHome,
		_ => null,
	};
}

internal sealed class ButtonLink(Command command, Button button) : CommandLink(command) {
	public override bool IsLive => !button.IsDisposed;

	public override void Describe() {
		string label = CommandLabel.WithoutShortcut(Command.Label);
		if (button.Label != label) button.Label = label;
	}

	public override void SetState(bool isEnabled, bool? isChecked) => button.IsEnabled = isEnabled;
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

	public static void Remove(CommandLink link) => Links.Remove(link);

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
