using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Interop;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// 削除、名前の変更、コピーと貼り付け。
	/// 移動はすべて TransferFiles を通り、ソースの移動の補助(FinishSourceMove、FinishIncludeFix)もここから呼ぶ。
	/// </summary>
	public partial class MainWindow
	{
		/// <summary>このツールのメニューの「削除」(ごみ箱へ)。paths はメニューを選んだときに求める。</summary>
		MenuItem DeleteMenuItem(Func<IList<string>> paths)
		{
			var item = ToolMenuItem("削除", () =>
			{
				IList<string> targets;
				try
				{
					targets = paths();
				}
				catch (Exception error)
				{
					Toast(error.Message);
					return;
				}
				DeletePaths(targets, false);
			});
			item.InputGestureText = "Delete";
			return item;
		}

		/// <summary>
		/// ごみ箱へ移す。permanent(Shift+Delete)なら完全に削除する。
		/// 消すソース(.h など。フォルダなら中のもの)を指している #include が Source と Plugins にあれば、確認の画面に出し、消したあとに行ごと消す。
		/// そのときはこちらで確認するので、シェルの確認は出さない。なければ確認はシェルが出す。
		/// </summary>
		void DeletePaths(IList<string> paths, bool permanent)
		{
			if (paths.Count == 0)
			{
				return;
			}
			// 消したあとは #include を解決できないので、先に探す。
			IncludeRemovePlan includePlan = null;
			if (project != null)
			{
				try
				{
					includePlan = IncludeFix.PlanRemove(paths, ProjectDir);
				}
				catch (Exception error)
				{
					AppendRows(new List<LogRow> { new LogRow(Now(), $"#include の削除: 探せませんでした: {error.Message}", "warning") });
				}
			}
			var confirmed = false;
			if (includePlan != null)
			{
				var items = paths.Select(path => "削除: " + RelativeToProject(path))
					.Concat(includePlan.Describe().Select(line => "#include を消す: " + line))
					.ToList();
				var message = $"{paths.Count} 個の項目を{(permanent ? "完全に削除" : "ごみ箱へ移")}します。\n"
					+ "消すファイルを指している #include の行も消します(行ごと消します。エクスプローラの Ctrl+Z では戻りません)。";
				var dialog = new ConfirmDialog("削除", message, items, "削除") { Owner = this };
				if (dialog.ShowDialog() != true)
				{
					return;
				}
				confirmed = true;
			}
			try
			{
				FileOperations.Delete(WindowHandle, paths, !permanent, confirmed);
			}
			catch (Exception error)
			{
				Toast(error.Message);
			}
			// 取り消したもの、消せなかったものを指す行は ApplyRemove が残す。
			if (includePlan != null)
			{
				FinishIncludeRemove(includePlan);
			}
			RefreshExplorer();
		}

		/// <summary>ファイルを消したあと。消したファイルを指していた #include の行を消し、ログに出す。</summary>
		void FinishIncludeRemove(IncludeRemovePlan plan)
		{
			var warnings = new List<string>();
			List<string> notes;
			string failure = null;
			try
			{
				notes = IncludeFix.ApplyRemove(plan, warnings);
			}
			catch (Exception error)
			{
				notes = new List<string>();
				failure = error.Message;
			}
			if (notes.Count == 0 && warnings.Count == 0 && failure == null)
			{
				return;
			}
			const string label = "#include の削除";
			var logRows = new List<LogRow> { new LogRow(Now(), label, "system") };
			logRows.AddRange(notes.Select(note => new LogRow(Now(), "  " + note, "system")));
			logRows.AddRange(warnings.Select(note => new LogRow(Now(), "  " + note, "warning")));
			if (failure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: 途中で止まりました: {failure}", "error"));
			}
			AppendRows(logRows);
			if (failure != null)
			{
				Toast($"#include の削除が途中で止まりました。バッチ実行タブのログを確認してください: {failure}");
			}
			else if (warnings.Count > 0)
			{
				Toast("消せなかった #include があります。バッチ実行タブのログを確認してください。");
			}
			else
			{
				Toast($"#include を {notes.Count} 行消しました。", true);
			}
		}

		/// <summary>dir(相対パス)の中の name の名前を変える。ダイアログの中で変更まで行う。</summary>
		void RenameItem(string dir, string name, bool isDir)
		{
			string full;
			string dirFull;
			try
			{
				full = FullPath(FileTree.Join(dir, name));
				dirFull = FullPath(dir);
			}
			catch (Exception error)
			{
				Toast(error.Message);
				return;
			}
			NewItemDialog dialog = null;
			IncludeFixPlan includePlan = null;
			var projectDir = ProjectDir;
			var request = new NewItemRequest
			{
				Title = "名前の変更",
				NameLabel = "新しい名前",
				DefaultName = name,
				SelectStem = !isDir,
				TargetLabel = "場所",
				TargetDir = dirFull,
				OkText = "変更",
				Create = (newName, template) =>
				{
					if (newName == name)
					{
						return new List<string> { name };
					}
					var error = NewFile.CheckFileName(newName);
					if (error != null)
					{
						throw new ArgumentException(error);
					}
					// ソースなら、名前を変えたあと #include を直せるように、動くファイルを先に覚える。
					try
					{
						includePlan = IncludeFix.PlanRename(full, newName, projectDir);
					}
					catch (Exception)
					{
						includePlan = null;
					}
					// 名前が重なったときの確認などはシェルが出すので、ダイアログの上に出るようにする。
					var owner = dialog != null ? new WindowInteropHelper(dialog).Handle : WindowHandle;
					if (!FileOperations.Rename(owner, full, newName))
					{
						throw new OperationCanceledException("名前を変更しませんでした。");
					}
					return new List<string> { newName };
				},
			};
			dialog = new NewItemDialog(request) { Owner = this };
			if (dialog.ShowDialog() != true)
			{
				return;
			}
			var renamed = dialog.Created.FirstOrDefault();
			if (renamed == null || renamed == name)
			{
				return;
			}
			if (isDir)
			{
				RemapPath(FileTree.Join(dir, name), FileTree.Join(dir, renamed));
			}
			if (string.Equals(dir, listPath, StringComparison.OrdinalIgnoreCase))
			{
				SetListSelection(renamed);
			}
			RefreshExplorer();
			if (includePlan != null)
			{
				FinishIncludeFix(includePlan);
			}
		}

		void CopyToClipboard(string[] paths, bool cut)
		{
			if (paths.Length == 0)
			{
				return;
			}
			try
			{
				FileClipboard.Set(paths, cut);
			}
			catch (Exception error)
			{
				Toast($"クリップボードに置けません: {error.Message}");
			}
		}

		/// <summary>一覧に表示しているフォルダへ貼り付ける。</summary>
		void Paste()
		{
			if (project == null)
			{
				return;
			}
			string[] paths;
			bool cut;
			try
			{
				paths = FileClipboard.Get(out cut);
			}
			catch (Exception error)
			{
				Toast($"クリップボードを読めません: {error.Message}");
				return;
			}
			if (paths == null || paths.Length == 0)
			{
				return;
			}
			if (TransferFiles(paths, listPath, cut) && cut)
			{
				FileClipboard.Clear();
			}
		}

		/// <summary>target(相対パスのフォルダ)へコピーか移動する。最後まで行えたら true。</summary>
		bool TransferFiles(IList<string> paths, string target, bool move)
		{
			string targetFull;
			try
			{
				targetFull = FullPath(target);
			}
			catch (Exception error)
			{
				Toast(error.Message);
				return false;
			}
			if (paths.Any(path => FileOperations.IsSameOrInside(targetFull, path)))
			{
				Toast(move ? "フォルダをそれ自身の中へは移動できません。" : "フォルダをそれ自身の中へはコピーできません。");
				return false;
			}
			// 同じフォルダへのコピーは名前が変わるので、選び直さない。
			var sameDir = paths.Any(path => FileOperations.SameDir(Path.GetDirectoryName(path), targetFull));
			SourceMovePlan sourcePlan = null;
			IncludeFixPlan includePlan = null;
			if (move)
			{
				try
				{
					sourcePlan = SourceMove.Plan(paths, targetFull, ProjectDir);
					includePlan = IncludeFix.Plan(paths, targetFull, ProjectDir);
				}
				catch (Exception error)
				{
					Toast(error.Message);
					return false;
				}
			}
			bool done;
			try
			{
				if (sourcePlan != null)
				{
					foreach (var dir in sourcePlan.CreateDirs)
					{
						Directory.CreateDirectory(dir);
					}
					done = FileOperations.MoveEach(WindowHandle, sourcePlan.Moves);
				}
				else
				{
					done = move ? FileOperations.Move(WindowHandle, paths, targetFull) : FileOperations.Copy(WindowHandle, paths, targetFull);
				}
			}
			catch (Exception error)
			{
				Toast(error.Message);
				done = false;
			}
			if (sourcePlan != null)
			{
				// 途中で止めても、移動できたファイルの分は書き換える。
				FinishSourceMove(sourcePlan);
			}
			if (includePlan != null)
			{
				FinishIncludeFix(includePlan);
			}
			if (done && !sameDir && string.Equals(target, listPath, StringComparison.OrdinalIgnoreCase))
			{
				SetListSelection(paths.Select(Path.GetFileName).ToArray());
			}
			RefreshExplorer();
			return done;
		}

		/// <summary>別のモジュールへソースを移したあと。API マクロを書き換え、一緒に移した相方と書き換えをログに出す。</summary>
		void FinishSourceMove(SourceMovePlan plan)
		{
			// 何も移動していなければ(取り消したときなど)何もしない。
			if (!plan.Moves.Any(move => !File.Exists(move.Key) && !Directory.Exists(move.Key)))
			{
				return;
			}
			var label = $"ソースの移動 → {plan.Destination.Name}";
			var logRows = new List<LogRow> { new LogRow(Now(), label, "system") };
			foreach (var partner in plan.Partners)
			{
				var partnerTarget = plan.ApiTargets.First(item => string.Equals(item.From, partner, StringComparison.OrdinalIgnoreCase));
				var arrived = partnerTarget.Moved;
				logRows.Add(new LogRow(Now(), $"  {Path.GetFileName(partner)} も移動{(arrived ? "しました" : "できませんでした")}: {RelativeToProject(Path.GetDirectoryName(partnerTarget.To))}", arrived ? "system" : "error"));
			}
			logRows.AddRange(plan.Skipped.Select(note => new LogRow(Now(), "  " + note, "warning")));
			string failure = null;
			List<string> notes;
			try
			{
				notes = SourceMove.RewriteApi(plan);
			}
			catch (Exception error)
			{
				notes = new List<string>();
				failure = error.Message;
			}
			logRows.AddRange(notes.Select(note => new LogRow(Now(), "  " + note, "system")));
			if (failure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: API の書き換えが途中で止まりました: {failure}", "error"));
			}

			// API を書き換えたあとのヘッダーから型を拾い、CoreRedirects を足す。
			string redirectFailure = null;
			var redirects = new List<string>();
			try
			{
				redirects = SourceMove.AddRedirects(plan);
			}
			catch (Exception error)
			{
				redirectFailure = error.Message;
			}
			if (redirects.Count > 0)
			{
				logRows.Add(new LogRow(Now(), "  Config\\DefaultEngine.ini の [CoreRedirects]", "system"));
				logRows.AddRange(redirects.Select(note => new LogRow(Now(), "    " + note, "system")));
			}
			if (redirectFailure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: CoreRedirects を足せませんでした: {redirectFailure}", "error"));
			}
			AppendRows(logRows);

			if (failure != null)
			{
				Toast($"API の書き換えが途中で止まりました。バッチ実行タブのログを確認してください: {failure}");
			}
			else if (redirectFailure != null)
			{
				Toast($"CoreRedirects を足せませんでした。バッチ実行タブのログを確認してください: {redirectFailure}");
			}
			else if (plan.Skipped.Count > 0)
			{
				Toast("一緒に移動しなかったファイルか、API を書き換えなかったフォルダがあります。バッチ実行タブのログを確認してください。");
			}
			else
			{
				var parts = new List<string>();
				var movedPartners = plan.ApiTargets.Where(target => target.Moved && plan.Partners.Contains(target.From, StringComparer.OrdinalIgnoreCase)).ToList();
				if (movedPartners.Count > 0)
				{
					parts.Add($"{string.Join("、", movedPartners.Select(target => Path.GetFileName(target.To)))} も移動しました");
				}
				if (notes.Count > 0)
				{
					parts.Add($"API を {plan.NewApi} に書き換えました");
				}
				if (redirects.Count > 0)
				{
					parts.Add("CoreRedirects を更新しました");
				}
				if (parts.Count > 0)
				{
					Toast(string.Join("。", parts) + "。", true);
				}
			}
		}

		/// <summary>同じモジュールの中でソースを移したあと(名前の変更のあとも)。#include を直し、ログに出す。</summary>
		void FinishIncludeFix(IncludeFixPlan plan)
		{
			var warnings = new List<string>();
			List<string> notes;
			string failure = null;
			try
			{
				notes = IncludeFix.Apply(plan, warnings);
			}
			catch (Exception error)
			{
				notes = new List<string>();
				failure = error.Message;
			}
			if (notes.Count == 0 && warnings.Count == 0 && failure == null)
			{
				return;
			}
			const string label = "#include の修正";
			var logRows = new List<LogRow> { new LogRow(Now(), label, "system") };
			logRows.AddRange(notes.Select(note => new LogRow(Now(), "  " + note, "system")));
			logRows.AddRange(warnings.Select(note => new LogRow(Now(), "  " + note, "warning")));
			if (failure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: 途中で止まりました: {failure}", "error"));
			}
			AppendRows(logRows);
			if (failure != null)
			{
				Toast($"#include の修正が途中で止まりました。バッチ実行タブのログを確認してください: {failure}");
			}
			else if (warnings.Count > 0)
			{
				Toast("直せなかった #include があります。バッチ実行タブのログを確認してください。");
			}
			else
			{
				Toast($"#include を {notes.Count} か所直しました。", true);
			}
		}

		string RelativeToProject(string fullPath)
		{
			var dir = (ProjectDir ?? "").TrimEnd('\\');
			var path = fullPath.TrimEnd('\\');
			return path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) ? path.Substring(dir.Length + 1) : path;
		}
	}
}
