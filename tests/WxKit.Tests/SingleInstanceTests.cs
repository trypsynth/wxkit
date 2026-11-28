using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WxKit.Tests;

// The other copies are this test application run again, as a process of its own, since
// wxWidgets counts a lock its own process holds as no other copy on Linux and macOS. Other tests
// run it the same way, for what an application does before Application.Run.
public partial class SingleInstanceTests {
	internal const string AnotherCopy = "--wxkit-another-copy";
	private const int Delivered = 10;
	private const int First = 11;
	private const int Running = 12;
	private const int NotRunning = 13;
	private const int Failed = 14;
	// Long enough to read a hung copy's threads, while that hang is looked into.
	internal static readonly TimeSpan CopyWait = TimeSpan.FromMinutes(2);

	// For looking into the copies that aren't waited for: whether a web view, whose engine starts
	// processes of its own, changes SIGCHLD's handler, which is how .NET learns a process exited.
	[Fact]
	public Task WaitsForAnotherCopyAfterAWebView() => Gui.WithFrame(async frame => {
		Assert.SkipUnless(OperatingSystem.IsLinux() && WebView.IsAvailable, "This looks into Linux's web view.");
		string name = UniqueName();
		nint before = ChildSignalHandler();
		Assert.Equal(NotRunning, await RunAnotherCopy("check", name, string.Empty));
		WebView view = new(frame);
		TaskCompletionSource loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
		view.Loaded += (_, _) => loaded.TrySetResult();
		frame.Show();
		view.NavigateToString("<html><body>Hello</body></html>");
		await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
		nint after = ChildSignalHandler();
		Console.Error.WriteLine($"SIGCHLD's handler was {before:X}, and is {after:X} after a web view");
		Assert.Equal(NotRunning, await RunAnotherCopy("check", name, string.Empty));
	}, TimeSpan.FromMinutes(2));

	// The first field of a struct sigaction is its handler.
	private static unsafe nint ChildSignalHandler() {
		byte* action = stackalloc byte[256];
		return GetSignalAction(17, null, action) == 0 ? *(nint*)action : -1;
	}

	[LibraryImport("libc", EntryPoint = "sigaction")]
	private static unsafe partial int GetSignalAction(int signal, byte* action, byte* old);

	// For looking into another copy that sometimes doesn't exit after Main returns.
	[Fact]
	public Task ExitsEveryTime() => Gui.Run(async () => {
		string name = UniqueName();
		for (int run = 0; run < 40; run++) Assert.Equal(NotRunning, await RunAnotherCopy("check", name, string.Empty));
	}, TimeSpan.FromMinutes(5));

	[Fact]
	public Task TellsWhetherAnotherCopyIsRunning() => Gui.Run(async () => {
		string name = UniqueName();
		string? folder = OperatingSystem.IsWindows() ? null : Directory.CreateTempSubdirectory("wxkit-checker-").FullName;
		try {
			using (SingleInstanceChecker first = new(name, folder)) {
				Assert.False(first.IsAnotherRunning);
				Assert.Equal(Running, await RunAnotherCopy("check", name, folder ?? string.Empty));
			}
			Assert.Equal(NotRunning, await RunAnotherCopy("check", name, folder ?? string.Empty));
		} finally {
			if (folder is not null) Directory.Delete(folder, true);
		}
	}, CopyWait);

	[Fact]
	public Task HandsAMessageToTheFirstCopy() => Gui.Run(async () => {
		string name = UniqueName();
		using SingleInstance? first = SingleInstance.Claim(name, []);
		Assert.NotNull(first);
		TaskCompletionSource<(IReadOnlyList<string> Message, bool OnGuiThread)> received = new();
		first.MessageReceived += (_, e) => received.TrySetResult((e.Message, Application.IsGuiThread));
		Assert.Equal(Delivered, await RunAnotherCopy("claim", name, "one", "two three", "café", ""));
		(IReadOnlyList<string> message, bool onGuiThread) = await received.Task.WaitAsync(Gui.Timeout);
		Assert.Equal(["one", "two three", "café", ""], message);
		Assert.True(onGuiThread);
	}, CopyWait);

	[Fact]
	public Task KeepsMessagesUntilThereIsAHandler() => Gui.Run(async () => {
		string name = UniqueName();
		using SingleInstance? first = SingleInstance.Claim(name, []);
		Assert.NotNull(first);
		Assert.Equal(Delivered, await RunAnotherCopy("claim", name, "early"));
		Assert.Equal(Delivered, await RunAnotherCopy("claim", name));
		List<IReadOnlyList<string>> messages = [];
		TaskCompletionSource both = new();
		first.MessageReceived += (_, e) => {
			messages.Add(e.Message);
			if (messages.Count == 2) both.TrySetResult();
		};
		await both.Task.WaitAsync(Gui.Timeout);
		Assert.Equal([["early"], []], messages);
	}, CopyWait);

	[Fact]
	public Task LetsTheNextCopyBeFirstOnceDisposed() => Gui.Run(async () => {
		string name = UniqueName();
		SingleInstance? first = SingleInstance.Claim(name, []);
		Assert.NotNull(first);
		first.Dispose();
		Assert.Equal(First, await RunAnotherCopy("claim", name));
	}, CopyWait);

	// As macOS's temporary folder is, which made the whole path longer than a socket's can be.
	[Fact]
	public void ShortensASocketPathThatWouldBeTooLong() {
		string folder = "/var/folders/20/jp1_0n3n7kndh6rnbqb5344m0000gn/T/wxkit-runner";
		Assert.Equal($"{folder}/short.sock", SingleInstance.SocketPath(folder, "short").Replace(Path.DirectorySeparatorChar, '/'));
		string hashed = SingleInstance.SocketPath(folder, "wxkit-test-50ed0038d6ba4deb85a6bdac46c41f0b").Replace(Path.DirectorySeparatorChar, '/');
		Assert.StartsWith(folder + "/", hashed);
		Assert.True(hashed.Length <= 100, hashed);
		Assert.Equal(hashed, SingleInstance.SocketPath(folder, "wxkit-test-50ed0038d6ba4deb85a6bdac46c41f0b").Replace(Path.DirectorySeparatorChar, '/'));
		Assert.Throws<IOException>(() => SingleInstance.SocketPath(new string('x', 95), "name"));
	}

	[Fact]
	public void RejectsBadNamesAndMessages() {
		Assert.Throws<ArgumentException>(() => SingleInstance.Claim("my app", []));
		Assert.Throws<ArgumentException>(() => SingleInstance.Claim("../escape", []));
		Assert.Throws<ArgumentException>(() => SingleInstance.Claim(UniqueName(), [new string('x', SingleInstance.MaxMessageBytes)]));
	}

	[Fact]
	public void EncodesMessagesAndRejectsBrokenOnes() {
		string[] parts = [@"C:\My Books\one.epub", "", "https://example.org/two.pdf", "café"];
		byte[] frame = SingleInstance.Encode(parts);
		Assert.Equal(frame.Length - 4, BitConverter.ToInt32(frame, 0));
		byte[] body = frame[4..];
		Assert.Equal(parts, SingleInstance.Decode(body));
		Assert.Equal([], SingleInstance.Decode(SingleInstance.Encode([])[4..]));
		Assert.Null(SingleInstance.Decode(body[..^1]));
		Assert.Null(SingleInstance.Decode([.. body, (byte)'x']));
		Assert.Null(SingleInstance.Decode("GET / HTTP/1.1\r\n"u8));
		Assert.Null(SingleInstance.Decode([1, 0, 0, 0, 2, 0, 0, 0, 0xFF, 0xFE]));
		Assert.Null(SingleInstance.Decode([0xFF, 0xFF, 0xFF, 0x7F]));
	}

	// The other copy: check name folder, or claim name message..., which exits with what it found,
	// or translate language text, which writes the translation.
	internal static int RunAsAnotherCopy(string[] args) {
		Console.Error.WriteLine("started");
		try {
			if (args is ["translate", string language, string text]) {
				using Translations translations = Translations.Use("WxKit.Tests", language);
				Console.Out.Write(Translations.Translate(text));
				return Delivered;
			}
			if (args is ["check", string name, string folder]) {
				using SingleInstanceChecker checker = new(name, folder.Length == 0 ? null : folder);
				return checker.IsAnotherRunning ? Running : NotRunning;
			}
			if (args is ["claim", string claimed, .. string[] message]) {
				using SingleInstance? instance = SingleInstance.Claim(claimed, message);
				return instance is null ? Delivered : First;
			}
		} catch (Exception error) {
			Console.Error.WriteLine(error);
		}
		return Failed;
	}

	private static async Task<int> RunAnotherCopy(params string[] args) => (await RunAnotherProcess(args)).ExitCode;

	internal static async Task<(int ExitCode, string Output)> RunAnotherProcess(params string[] args) {
		string path = Environment.ProcessPath!;
		ProcessStartInfo start = new(path) { RedirectStandardError = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
		start.Environment["COREHOST_TRACE"] = "1";
		start.Environment["COREHOST_TRACE_VERBOSITY"] = "3";
		// Run as dotnet WxKit.Tests.dll, the other copy needs the assembly too.
		if (Path.GetFileNameWithoutExtension(path) == "dotnet") start.ArgumentList.Add(typeof(SingleInstanceTests).Assembly.Location);
		start.ArgumentList.Add(AnotherCopy);
		foreach (string arg in args) start.ArgumentList.Add(arg);
		Console.Error.WriteLine($"Starting another copy: {string.Join(' ', args)}");
		using Process process = Process.Start(start)!;
		int id = process.Id;
		Console.Error.WriteLine($"Started another copy, {id}");
		// Off the GUI thread, which may be what's stuck.
		_ = Task.Run(async () => {
			await Task.Delay(TimeSpan.FromSeconds(3));
			try {
				if (process.HasExited) return;
			} catch (Exception) {
				return;
			}
			Console.Error.WriteLine(File.Exists($"/proc/{id}/stat") ? $"Another copy, {id}, hasn't been waited for:\n{Threads(id, gdb: true)}\nThis process's threads:\n{Threads(Environment.ProcessId, gdb: false)}" : $"Another copy, {id}, is gone, though .NET hasn't seen it exit.");
		});
		Task<string> errors = process.StandardError.ReadToEndAsync();
		Task<string> output = process.StandardOutput.ReadToEndAsync();
		try {
			await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
		} catch (TimeoutException) {
			process.Kill(entireProcessTree: true);
			string written = await output.WaitAsync(TimeSpan.FromSeconds(1)).ContinueWith(static read => read.IsCompletedSuccessfully ? read.Result : "(unread)");
			string errorsWritten = await errors.WaitAsync(TimeSpan.FromSeconds(1)).ContinueWith(static read => read.IsCompletedSuccessfully ? read.Result : "(unread)");
			throw new TimeoutException($"The other copy didn't exit.\nIts output: {written}\nIts errors, last part: {errorsWritten[Math.Max(0, errorsWritten.Length - 1500)..]}");
		}
		Assert.True(process.ExitCode != Failed, await errors);
		return (process.ExitCode, await output);
	}

	// A hung process's threads: their names and what they wait in, and their stacks from gdb, which
	// only root can attach with on Ubuntu.
	private static string Threads(int id, bool gdb) {
		if (!OperatingSystem.IsLinux()) return "(only read on Linux)";
		System.Text.StringBuilder text = new();
		try {
			text.AppendLine($"stat: {File.ReadAllText($"/proc/{id}/stat").Trim()}");
		} catch (IOException) {
		}
		foreach (string task in Directory.GetDirectories($"/proc/{id}/task")) {
			try {
				text.AppendLine($"{Path.GetFileName(task)} {File.ReadAllText(Path.Combine(task, "comm")).Trim()} in {File.ReadAllText(Path.Combine(task, "wchan")).Trim()}");
			} catch (IOException) {
			}
		}
		if (!gdb) return text.ToString();
		try {
			ProcessStartInfo start = new("sudo", ["-n", "timeout", "-k", "5", "40", "gdb", "-nx", "-p", id.ToString(System.Globalization.CultureInfo.InvariantCulture), "-batch", "-ex", "thread apply all bt"]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
			using Process debugger = Process.Start(start)!;
			debugger.StandardInput.Close();
			Task<string> errors = debugger.StandardError.ReadToEndAsync();
			text.Append(debugger.StandardOutput.ReadToEnd());
			debugger.WaitForExit();
			text.Append(errors.Result);
		} catch (Exception error) {
			text.AppendLine(error.Message);
		}
		return text.ToString();
	}

	private static string UniqueName() => $"wxkit-test-{Guid.NewGuid():N}";
}
