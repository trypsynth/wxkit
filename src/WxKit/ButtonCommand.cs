namespace WxKit;

public unsafe partial class Button {
	private ButtonLink? _commandLink;

	/// <summary>
	/// The command that clicking the button runs, or null for none. Setting it gives the button the
	/// command's label, without its shortcut, and from then on the button is enabled as the command
	/// says. <see cref="Click"/> is still raised. A button doesn't show
	/// <see cref="Command.IsChecked"/>. Setting it to null leaves the button as it is, but no longer
	/// tied to the command.
	/// </summary>
	public Command? Command {
		get => _commandLink?.Command;
		set {
			_ = Native;
			if (_commandLink is ButtonLink old) {
				if (old.Command == value) return;
				Click -= old.Command.OnChosen;
				CommandLinks.Remove(old);
				_commandLink = null;
			}
			if (value is null) return;
			_commandLink = new ButtonLink(value, this);
			_commandLink.Describe();
			Click += value.OnChosen;
			CommandLinks.Add(_commandLink);
		}
	}
}
