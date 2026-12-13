using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace UPP.Core
{
	/// <summary>
	/// バッチとコマンドの実行。出力は裏のスレッドで行に分けて Lines に積み、画面がタイマーで取り出す。
	/// 終了後、出力の読み切りを待つのは DrainTimeout まで。
	/// バッチが起動した常駐プロセスがパイプを持ち続けても、完了扱いにできるようにする。
	/// </summary>
	sealed class Job
	{
		static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(2);
		static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
		static readonly Encoding Cp932 = Encoding.GetEncoding(932);

		readonly Process process;
		readonly Stopwatch watch = Stopwatch.StartNew();
		volatile bool finished;

		public string Label { get; }
		public string CommandLine { get; }
		public int ProcessId { get; }
		public bool StopRequested { get; private set; }
		public bool Finished => finished;
		public int? ExitCode { get; private set; }
		public TimeSpan Elapsed => watch.Elapsed;
		public ConcurrentQueue<string> Lines { get; } = new ConcurrentQueue<string>();

		Job(string label, string commandLine, Process process)
		{
			Label = label;
			CommandLine = commandLine;
			this.process = process;
			ProcessId = process.Id;
		}

		public static Job Start(string label, string commandLine, ProcessStartInfo info)
		{
			info.UseShellExecute = false;
			info.CreateNoWindow = true;
			info.RedirectStandardInput = true;
			info.RedirectStandardOutput = true;
			info.RedirectStandardError = true;
			var process = new Process { StartInfo = info };
			try
			{
				process.Start();
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"{label} を起動できません: {e.Message}", e);
			}
			// 入力は渡さない(Tauri版の Stdio::null と同じ)。
			try
			{
				process.StandardInput.Close();
			}
			catch (Exception)
			{
			}
			var job = new Job(label, commandLine, process);
			job.Run();
			return job;
		}

		void Run()
		{
			var readers = new CountdownEvent(2);
			StartReader(process.StandardOutput.BaseStream, readers);
			StartReader(process.StandardError.BaseStream, readers);
			var waiter = new Thread(() =>
			{
				process.WaitForExit();
				int? code = null;
				try
				{
					code = process.ExitCode;
				}
				catch (Exception)
				{
				}
				readers.Wait(DrainTimeout);
				ExitCode = code;
				watch.Stop();
				finished = true;
			});
			waiter.IsBackground = true;
			waiter.Start();
		}

		void StartReader(Stream stream, CountdownEvent done)
		{
			var thread = new Thread(() =>
			{
				var splitter = new LineSplitter();
				var chunk = new byte[8192];
				try
				{
					int count;
					while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
					{
						foreach (var line in splitter.Feed(chunk, count))
						{
							Lines.Enqueue(Decode(line));
						}
					}
				}
				catch (Exception)
				{
				}
				var last = splitter.Finish();
				if (last != null)
				{
					Lines.Enqueue(Decode(last));
				}
				done.Signal();
			});
			thread.IsBackground = true;
			thread.Start();
		}

		/// <summary>UTF-8として読めなければ、日本語版Windowsのコンソール既定であるCP932として読む。</summary>
		public static string Decode(byte[] bytes)
		{
			try
			{
				return Utf8Strict.GetString(bytes);
			}
			catch (DecoderFallbackException)
			{
				return Cp932.GetString(bytes);
			}
		}

		public void Stop()
		{
			StopRequested = true;
			KillTree(ProcessId, false);
		}

		/// <summary>子プロセスごと止める。wait なら終わるまで待つ(ツールを閉じるとき)。</summary>
		public static void KillTree(int pid, bool wait)
		{
			var info = new ProcessStartInfo("taskkill", $"/T /F /PID {pid}")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
			};
			try
			{
				using (var killer = Process.Start(info))
				{
					if (wait)
					{
						killer?.WaitForExit(5000);
					}
				}
			}
			catch (Exception)
			{
			}
		}

		/// <summary>cmd.exe でバッチを実行する。引数は設定画面で入力された文字列をそのまま渡す。</summary>
		public static ProcessStartInfo CmdStartInfo(string path, string args, string cwd)
		{
			return new ProcessStartInfo("cmd.exe", $"/D /S /C \"\"{path}\" {args}\"")
			{
				WorkingDirectory = cwd,
			};
		}

		/// <summary>
		/// コマンド(ツールに書いたもの)を、一時的なバッチファイルの中身にする。改行は CRLF にそろえる。
		/// cmd.exe はバッチファイルを CP932 で読むので CP932 で書く。CP932 にない文字があれば、先頭で chcp 65001 にして UTF-8 で書く。
		/// </summary>
		public static byte[] CommandScript(string command)
		{
			var text = command.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
			if (!text.EndsWith("\r\n", StringComparison.Ordinal))
			{
				text += "\r\n";
			}
			try
			{
				return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetBytes(text);
			}
			catch (EncoderFallbackException)
			{
				return new UTF8Encoding(false).GetBytes("@chcp 65001 >nul\r\n" + text);
			}
		}

		/// <summary>.uproject と同じ場所に bin フォルダがあれば、PATH の先頭に加える。</summary>
		public static void AddProjectBin(ProcessStartInfo info, string projectDir)
		{
			var bin = Path.Combine(projectDir, "bin");
			if (!Directory.Exists(bin))
			{
				return;
			}
			var path = info.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? "";
			info.EnvironmentVariables["PATH"] = path.Length > 0 ? bin + ";" + path : bin;
		}
	}
}
