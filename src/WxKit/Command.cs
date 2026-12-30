namespace WxKit;

/// <summary>
/// Something the user can do, such as saving a file, defined once for every menu,
/// toolbar, and button it is on. It has the label, the shortcut, and the help, says when it can be
/// used and whether it is checked, and runs the same code from all of them.
/// </summary>
/// <remarks>
/// <para>
/// Nothing has to be told that <see cref="CanExecute"/> or <see cref="IsChecked"/> has changed.
/// WxKit calls them when the application goes idle, when a menu opens, and just before the command
/// runs, so both have to be quick, and neither should show a window. If one throws, what it
/// decides stays as it was, and <see cref="Application.UnhandledException"/> is raised, once until
/// it works again.
/// </para>
/// <para>
/// A command can be on any number of menus, toolbars, and buttons. Make it on any thread, but use it on the GUI thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// Command undo = new(StandardId.Undo, () => text.Undo()) { CanExecute = () => text.CanUndo };
/// Command wrap = new("&amp;Word Wrap\tCtrl+W", ToggleWrap) { IsChecked = () => wraps };
/// edit.Append(undo);
/// toolBar.AddTool(undo);
/// undoButton.Command = undo;
/// format.Append(wrap);
/// </code>
/// </example>
public sealed class Command {
	private readonly Action? _execute;
	private readonly Func<Task>? _executeAsync;
	private string? _label;
	private string _help = string.Empty;
	private Bitmap? _bitmap;
	private bool _hasFailed;

	/// <summary>Makes a command that runs <paramref name="execute"/>.</summary>
	/// <param name="label">The label, as for <see cref="MenuItem.Label"/>: an ampersand comes before its mnemonic, and a tab before its shortcut, as in "&amp;Go To Line...\tCtrl+G".</param>
	/// <param name="execute">What the command does.</param>
	public Command(string label, Action execute) {
		ArgumentException.ThrowIfNullOrEmpty(label);
		ArgumentNullException.ThrowIfNull(execute);
		_label = label;
		_execute = execute;
	}

	/// <summary>Makes a command that runs <paramref name="execute"/>, and that can't be run again until its task ends.</summary>
	/// <param name="label">The label, as for <see cref="MenuItem.Label"/>: an ampersand comes before its mnemonic, and a tab before its shortcut, as in "&amp;Go To Line...\tCtrl+G".</param>
	/// <param name="execute">What the command does. An exception its task ends with goes to <see cref="Application.UnhandledException"/>.</param>
	public Command(string label, Func<Task> execute) {
		ArgumentException.ThrowIfNullOrEmpty(label);
		ArgumentNullException.ThrowIfNull(execute);
		_label = label;
		_executeAsync = execute;
	}

	/// <summary>Makes a command with a standard id, and the platform's label and shortcut for it, that runs <paramref name="execute"/>.</summary>
	/// <param name="standardId">A <see cref="StandardId"/> with a standard label, such as <see cref="StandardId.Save"/>.</param>
	/// <param name="execute">What the command does.</param>
	/// <exception cref="ArgumentException">The id has no standard label.</exception>
	public Command(int standardId, Action execute) {
		ArgumentNullException.ThrowIfNull(execute);
		Id = VerifyStandard(standardId);
		_execute = execute;
	}

	/// <summary>
	/// Makes a command with a standard id, and the platform's label and shortcut for it, that runs
	/// <paramref name="execute"/>, and that can't be run again until its task ends.
	/// </summary>
	/// <param name="standardId">A <see cref="StandardId"/> with a standard label, such as <see cref="StandardId.Save"/>.</param>
	/// <param name="execute">What the command does. An exception its task ends with goes to <see cref="Application.UnhandledException"/>.</param>
	/// <exception cref="ArgumentException">The id has no standard label.</exception>
	public Command(int standardId, Func<Task> execute) {
		ArgumentNullException.ThrowIfNull(execute);
		Id = VerifyStandard(standardId);
		_executeAsync = execute;
	}

	/// <summary>
	/// The command's <see cref="StandardId"/>, which its menu items and tools have too, or
	/// <see cref="StandardId.Any"/> when it was made with a label, and each gets an id of its own.
	/// </summary>
	public int Id { get; } = StandardId.Any;

	/// <summary>
	/// The label, with an ampersand before its mnemonic, and its shortcut after a tab. Setting it
	/// changes it everywhere the command is.
	/// </summary>
	public string Label {
		get => _label ?? CommandLinks.StandardLabel(Id);
		set {
			ArgumentException.ThrowIfNullOrEmpty(value);
			_label = value;
			CommandLinks.Describe(this);
		}
	}

	/// <summary>
	/// What a frame's status bar says of the command while its menu item is highlighted. When it is
	/// empty, a new item with a standard id has the platform's.
	/// </summary>
	public string Help {
		get => _help;
		set {
			ArgumentNullException.ThrowIfNull(value);
			_help = value;
			CommandLinks.Describe(this);
		}
	}

	/// <summary>
	/// The picture on the command's toolbar buttons, or null for the platform's, which some standard
	/// ids have, such as <see cref="StandardId.Save"/>. The application still owns it.
	/// </summary>
	public Bitmap? Bitmap {
		get => _bitmap;
		set {
			_bitmap = value;
			CommandLinks.Describe(this);
		}
	}

	/// <summary>Says whether the command can be used now, or null when it always can. Menu items, tools, and buttons for one that can't are disabled.</summary>
	public Func<bool>? CanExecute { get; init; }

	/// <summary>Says whether the command is checked, or null for one that can't be. Running the command doesn't change it, so <c>execute</c> has to.</summary>
	public Func<bool>? IsChecked { get; init; }

	/// <summary>Whether the command is running, as it is until its task ends. It stays enabled meanwhile, but running it does nothing.</summary>
	public bool IsRunning { get; private set; }

	/// <summary>
	/// Runs the command, as choosing it does, unless it is already running or
	/// <see cref="CanExecute"/> says it can't be used. An exception from a command without a task
	/// is thrown from here.
	/// </summary>
	public void Execute() {
		Application.VerifyAccess();
		if (IsRunning || CanExecute?.Invoke() == false) return;
		if (_executeAsync is not null) {
			ExecuteAsync(_executeAsync);
			return;
		}
		IsRunning = true;
		try {
			_execute!();
		} finally {
			IsRunning = false;
		}
	}

	internal string? OwnLabel => _label;

	// wxWidgets has already toggled a checked item by now.
	internal void OnChosen(object? sender, CommandEventArgs e) {
		try {
			Execute();
		} finally {
			CommandLinks.Refresh(this);
		}
	}

	internal bool TryGetState(out bool isEnabled, out bool? isChecked) {
		isEnabled = false;
		isChecked = null;
		try {
			isEnabled = CanExecute?.Invoke() ?? true;
			isChecked = IsChecked?.Invoke();
			_hasFailed = false;
			return true;
		} catch (Exception error) {
			if (_hasFailed) return false;
			_hasFailed = true;
			Application.ReportException(error);
			return false;
		}
	}

	private async void ExecuteAsync(Func<Task> execute) {
		IsRunning = true;
		try {
			await execute();
		} finally {
			IsRunning = false;
		}
	}

	private static int VerifyStandard(int id) => CommandLinks.StandardLabel(id).Length > 0 ? id : throw new ArgumentException($"The id {id} has no standard label. Give the command a label instead.", "standardId");
}
