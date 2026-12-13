using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace UPP.Core
{
	/// <summary>多重起動の禁止。2つ目の起動は引数を名前付きパイプで1つ目へ渡して終わる。</summary>
	sealed class SingleInstance : IDisposable
	{
		const int ConnectTimeoutMs = 3000;
		const int AsfwAny = -1;

		readonly Mutex mutex;
		readonly string pipeName;
		readonly bool owned;
		volatile bool disposed;

		public bool IsFirst => owned;

		public SingleInstance(string name)
		{
			mutex = new Mutex(true, @"Local\" + name, out owned);
			pipeName = name + "." + Environment.UserName;
		}

		public void SendToFirst(string[] args)
		{
			// 1つ目のウィンドウが前面に出られるようにする。
			AllowSetForegroundWindow(AsfwAny);
			try
			{
				using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out))
				{
					client.Connect(ConnectTimeoutMs);
					var data = Encoding.UTF8.GetBytes(string.Join("\n", args));
					client.Write(data, 0, data.Length);
					client.Flush();
				}
			}
			catch (Exception)
			{
				// 1つ目が応答しなければ何もしない。
			}
		}

		/// <summary>2つ目の起動から引数を受け取るたびに received を呼ぶ。呼ばれるのは裏のスレッド。</summary>
		public void Listen(Action<string[]> received)
		{
			var thread = new Thread(() =>
			{
				while (!disposed)
				{
					try
					{
						using (var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1))
						{
							server.WaitForConnection();
							string text;
							using (var reader = new StreamReader(server, Encoding.UTF8))
							{
								text = reader.ReadToEnd();
							}
							if (disposed)
							{
								return;
							}
							received(text.Length == 0 ? new string[0] : text.Split('\n'));
						}
					}
					catch (Exception)
					{
						if (disposed)
						{
							return;
						}
						Thread.Sleep(200);
					}
				}
			});
			thread.IsBackground = true;
			thread.Name = "SingleInstance";
			thread.Start();
		}

		public void Dispose()
		{
			disposed = true;
			if (owned)
			{
				try
				{
					mutex.ReleaseMutex();
				}
				catch (Exception)
				{
				}
			}
			mutex.Dispose();
		}

		[DllImport("user32.dll")]
		static extern bool AllowSetForegroundWindow(int processId);
	}
}
