namespace WxKit.Tests;

public class CommandTests {
	[Fact]
	public Task RunsFromEveryMenuItIsOn() => Gui.WithFrame(frame => {
		int runs = 0;
		Command mark = new("&Mark\tCtrl+M", () => runs++) { Help = "Marks the line" };
		Menu edit = new();
		Menu more = new();
		MenuItem first = edit.Append(mark);
		MenuItem second = more.Append(mark);
		edit.AppendSubMenu(more, "&More");
		Show(frame, edit);
		Assert.Equal("&Mark\tCtrl+M", first.Label);
		Assert.Equal("Marks the line", first.Help);
		Assert.Equal(MenuItemKind.Normal, first.Kind);
		Assert.Equal(StandardId.Any, mark.Id);
		Assert.NotEqual(first.Id, second.Id);
		Assert.True(frame.ProcessCommand(first.Id));
		Assert.True(frame.ProcessCommand(second.Id));
		mark.Execute();
		Assert.Equal(3, runs);
	});

	[Fact]
	public Task HasTheStandardLabelOfItsId() => Gui.WithFrame(frame => {
		Command undo = new(StandardId.Undo, () => { });
		Menu edit = new();
		MenuItem item = edit.Append(undo);
		MenuItem plain = edit.Append(StandardId.Undo);
		Assert.Equal(StandardId.Undo, item.Id);
		Assert.Equal(plain.Label, undo.Label);
		Assert.Equal(plain.Label, item.Label);
		Assert.Equal(plain.Help, item.Help);
		undo.Label = "Take &back\tCtrl+Z";
		Assert.Equal("Take &back\tCtrl+Z", item.Label);
		Show(frame, edit);
	});

	[Fact]
	public void RefusesAnIdWithNoLabel() {
		Assert.Throws<ArgumentException>(() => new Command(6000, () => { }));
		Assert.Throws<ArgumentException>(() => new Command("", () => { }));
		Assert.Throws<ArgumentNullException>(() => new Command("Go", (Action)null!));
	}

	[Fact]
	public Task FollowsItsStateWhenIdle() => Gui.WithFrame(async frame => {
		bool can = false;
		bool wraps = false;
		int runs = 0;
		Command wrap = new("&Wrap", () => {
			runs++;
			wraps = !wraps;
		}) { CanExecute = () => can, IsChecked = () => wraps };
		Menu format = new();
		MenuItem item = format.Append(wrap);
		Show(frame, format);
		Assert.Equal(MenuItemKind.Check, item.Kind);
		await Gui.WaitUntil(() => !item.IsEnabled);
		wrap.Execute();
		Assert.Equal(0, runs);
		can = true;
		await Gui.WaitUntil(() => item.IsEnabled);
		Assert.True(frame.ProcessCommand(item.Id));
		Assert.True(item.IsChecked);
		wraps = false;
		await Gui.WaitUntil(() => !item.IsChecked);
	});

	[Fact]
	public Task UndoesTheCheckOfACommandThatDidNotChange() => Gui.WithFrame(frame => {
		Command wrap = new("&Wrap", () => { }) { IsChecked = () => false };
		Menu format = new();
		MenuItem item = format.Append(wrap);
		Show(frame, format);
		Assert.True(frame.ProcessCommand(item.Id));
		Assert.False(item.IsChecked);
	});

	[Fact]
	public Task RefreshesAsItsMenuOpens() {
		if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
		return Gui.WithFrame(frame => {
			bool can = false;
			Command mark = new("&Mark", () => { }) { CanExecute = () => can };
			Menu edit = new();
			MenuItem item = edit.Append(mark);
			Show(frame, edit);
			Win32.OpenMenu(frame, 0);
			Assert.False(item.IsEnabled);
			can = true;
			Win32.OpenMenu(frame, 0);
			Assert.True(item.IsEnabled);
		});
	}

	[Fact]
	public Task RunsFromItsShortcutAsSoonAsItCan() {
		if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
		return Gui.WithFrame(async frame => {
			bool can = false;
			int runs = 0;
			Command mark = new("&Mark\tF9", () => runs++) { CanExecute = () => can };
			Menu edit = new();
			edit.Append(mark);
			Show(frame, edit);
			TextCtrl text = new(frame);
			frame.Show();
			Win32.OpenMenu(frame, 0);
			can = true;
			Win32.PostKeyDown(text, 0x78);
			await Gui.WaitUntil(() => runs == 1);
		});
	}

	[Fact]
	public Task RunsAnAsyncCommandOnceAtATime() => Gui.WithFrame(async frame => {
		TaskCompletionSource saved = new();
		int runs = 0;
		Command save = new(StandardId.Save, () => {
			runs++;
			return saved.Task;
		});
		Menu file = new();
		MenuItem item = file.Append(save);
		Show(frame, file);
		Assert.True(frame.ProcessCommand(item.Id));
		Assert.True(save.IsRunning);
		Assert.True(frame.ProcessCommand(item.Id));
		Assert.Equal(1, runs);
		await Task.Delay(50);
		Assert.True(item.IsEnabled);
		saved.SetResult();
		await Gui.WaitUntil(() => !save.IsRunning);
		save.Execute();
		Assert.Equal(2, runs);
	});

	[Fact]
	public Task ReportsWhatItThrows() => Gui.WithFrame(async frame => {
		Gui.TakeUnhandled();
		Command later = new("&Later", async () => {
			await Task.Yield();
			throw new InvalidOperationException("later");
		});
		later.Execute();
		await Gui.WaitUntil(() => !later.IsRunning);
		await Task.Delay(50);
		Assert.Equal("later", Assert.Single(Gui.TakeUnhandled()).Message);
		Command now = new("&Now", (Action)(() => throw new InvalidOperationException("now")));
		Assert.Throws<InvalidOperationException>(now.Execute);
		Assert.False(now.IsRunning);
		Menu menu = new();
		MenuItem item = menu.Append(now);
		Show(frame, menu);
		Assert.True(frame.ProcessCommand(item.Id));
		Assert.Equal("now", Assert.Single(Gui.TakeUnhandled()).Message);
	});

	[Fact]
	public Task ReportsAFailingCanExecuteOnce() => Gui.WithFrame(async frame => {
		Gui.TakeUnhandled();
		int asked = 0;
		Command broken = new("&Broken", () => { }) {
			CanExecute = () => {
				asked++;
				throw new InvalidOperationException("broken");
			},
		};
		Menu menu = new();
		menu.Append(broken);
		Show(frame, menu);
		await Gui.WaitUntil(() => asked > 3);
		Assert.Equal("broken", Assert.Single(Gui.TakeUnhandled()).Message);
	});

	[Fact]
	public Task LetsGoOfItemsThatAreGone() => Gui.WithFrame(async frame => {
		int asked = 0;
		Command mark = new("&Mark", () => { }) {
			CanExecute = () => {
				asked++;
				return true;
			},
		};
		Menu edit = new();
		MenuItem item = edit.Append(mark);
		using (Menu popup = new()) popup.Append(mark);
		Show(frame, edit);
		await Gui.WaitUntil(() => asked > 0);
		edit.Delete(item);
		await Task.Delay(50);
		asked = 0;
		await Task.Delay(100);
		Assert.Equal(0, asked);
		mark.Label = "&Other";
	});

	[Fact]
	public Task RunsFromTheApplicationMenuOnMacOS() => Gui.WithFrame(async frame => {
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS moves About, Preferences, and Exit to the application menu.");
		List<string> ran = [];
		Menu file = new();
		file.Append(new Command(StandardId.About, () => ran.Add("about")) { Label = "&About WxKit Tests" });
		file.Append(new Command(StandardId.Preferences, () => ran.Add("preferences")) { CanExecute = () => false });
		file.Append(new Command(StandardId.Exit, () => ran.Add("exit")));
		Show(frame, file);
		frame.Show();
		frame.Raise();
		DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
		while (!Cocoa.HasApplicationMenuItem("About WxKit Tests")) {
			Assert.SkipWhen(DateTime.UtcNow > deadline, "macOS installs a frame's menu bar only once the frame is active, which the runner's isn't.");
			await Task.Delay(10);
		}
		Cocoa.ChooseApplicationMenuItem("Preferences");
		Cocoa.ChooseApplicationMenuItem("Settings");
		Assert.True(Cocoa.ChooseApplicationMenuItem("About WxKit Tests"));
		Assert.True(Cocoa.ChooseApplicationMenuItem("Quit"));
		Assert.Equal(["about", "exit"], ran);
	});

	[Theory]
	[InlineData("&Save\tCtrl+S", "Save", "Ctrl+S")]
	[InlineData("Save &As...", "Save As", "")]
	[InlineData("Find\u2026\tCtrl+F", "Find", "Ctrl+F")]
	[InlineData("\u4FDD\u5B58(&S)...\tCtrl+S", "\u4FDD\u5B58", "Ctrl+S")]
	[InlineData("Cut && Paste", "Cut & Paste", "")]
	[InlineData("Print (draft)", "Print (draft)", "")]
	[InlineData("Odd&", "Odd", "")]
	public void SplitsALabel(string label, string plain, string shortcut) {
		Assert.Equal(plain, CommandLabel.Plain(label));
		Assert.Equal(OperatingSystem.IsMacOS() ? CommandLabel.OnMac(shortcut) : shortcut, CommandLabel.Shortcut(label));
	}

	[Fact]
	public void WritesShortcutsWithMacSymbols() {
		Assert.Equal("\u21E7\u2318S", CommandLabel.OnMac("Shift+Ctrl+S"));
		Assert.Equal("\u2303\u2325F5", CommandLabel.OnMac("RawCtrl+Alt+F5"));
	}

	[Fact]
	public Task RunsFromAToolBar() => Gui.WithFrame(async frame => {
		bool can = false;
		bool bold = false;
		int saves = 0;
		using Bitmap picture = new(16, 16);
		Command save = new(StandardId.Save, () => saves++) { Label = "&Save\tF8", Help = "Saves the file", CanExecute = () => can };
		Command embolden = new("&Bold", () => bold = !bold) { Bitmap = picture, IsChecked = () => bold };
		ToolBar toolBar = frame.CreateToolBar();
		ToolBarTool last = toolBar.AddTool(embolden);
		ToolBarTool first = toolBar.InsertTool(0, save);
		Assert.True(toolBar.Realize());
		Assert.Equal([first, last], toolBar.Tools);
		Assert.Equal(StandardId.Save, first.Id);
		Assert.Equal("Save", first.Label);
		Assert.Equal("Save (F8)", first.ShortHelp);
		Assert.Equal("Saves the file", first.LongHelp);
		Assert.Equal(MenuItemKind.Check, last.Kind);
		Assert.Equal("Bold", last.ShortHelp);
		await Gui.WaitUntil(() => !first.IsEnabled);
		can = true;
		bold = true;
		await Gui.WaitUntil(() => first.IsEnabled && last.IsToggled);
		save.Label = "&Keep\tF8";
		Assert.Equal("Keep (F8)", first.ShortHelp);
		using Bitmap other = new(16, 16);
		embolden.Bitmap = other;
		save.Bitmap = picture;
		save.Bitmap = null;
		Assert.True(toolBar.DeleteTool(last.Id));
		embolden.Label = "&Strong";
		if (!OperatingSystem.IsWindows()) return;
		Win32.Click(first);
		Assert.Equal(1, saves);
	});

	[Fact]
	public Task RefusesAToolWithNoPicture() => Gui.WithFrame(frame => {
		ToolBar toolBar = frame.CreateToolBar();
		Assert.Throws<ArgumentException>(() => toolBar.AddTool(new Command("&Go", () => { })));
		Assert.Throws<ArgumentException>(() => toolBar.AddTool(new Command(StandardId.ZoomFit, () => { })));
		Assert.Empty(toolBar.Tools);
	});

	[Fact]
	public Task HasAPictureForStandardIds() => Gui.WithFrame(frame => {
		ToolBar toolBar = frame.CreateToolBar();
		int[] ids = [StandardId.New, StandardId.Open, StandardId.Save, StandardId.SaveAs, StandardId.Print, StandardId.Undo, StandardId.Redo, StandardId.Cut, StandardId.Copy, StandardId.Paste, StandardId.Delete, StandardId.Find, StandardId.Replace];
		foreach (int id in ids) toolBar.AddTool(new Command(id, () => { }));
		Assert.Equal(ids.Length, toolBar.Tools.Count);
	});

	[Fact]
	public Task RunsFromAButton() => Gui.WithFrame(async frame => {
		bool can = false;
		List<string> ran = [];
		Command greet = new("&Greet...\tCtrl+G", () => ran.Add("greet")) { CanExecute = () => can };
		Command leave = new("&Leave", () => ran.Add("leave"));
		Panel panel = new(frame);
		Button button = new(panel, "Nothing") { Command = greet };
		button.Click += (_, _) => ran.Add("click");
		Assert.Same(greet, button.Command);
		Assert.Equal("&Greet...", button.Label);
		await Gui.WaitUntil(() => !button.IsEnabled);
		can = true;
		await Gui.WaitUntil(() => button.IsEnabled);
		greet.Label = "&Hello\tCtrl+G";
		Assert.Equal("&Hello", button.Label);
		if (OperatingSystem.IsWindows()) {
			Win32.Click(button);
			Assert.Equal(["greet", "click"], ran);
			ran.Clear();
		}
		button.Command = leave;
		greet.Label = "&Other";
		Assert.Equal("&Leave", button.Label);
		if (OperatingSystem.IsWindows()) {
			Win32.Click(button);
			Assert.Equal(["click", "leave"], ran);
			ran.Clear();
		}
		button.Command = null;
		Assert.Null(button.Command);
		Assert.Equal("&Leave", button.Label);
		if (OperatingSystem.IsWindows()) {
			Win32.Click(button);
			Assert.Equal(["click"], ran);
		}
		button.Destroy();
		leave.Label = "&Gone";
	});

	private static void Show(Frame frame, Menu menu) {
		MenuBar bar = new();
		bar.Append(menu, "&Menu");
		frame.MenuBar = bar;
	}
}
