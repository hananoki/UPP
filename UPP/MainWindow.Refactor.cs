using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// このツールのメニューのモジュール追加、モジュール名変更、クラス名変更。
	/// メニューの項目と、名前の入力 → 確認 → 実行 → ログの流れ。
	/// </summary>
	public partial class MainWindow
	{
		/// <summary>AngelScript のスクリプトの置き場(プロジェクトからの相対)。</summary>
		const string ScriptFolder = "Script";

		/// <summary>file(相対パス。.h か .cpp)で宣言している型があれば「クラス名変更」(複数なら型ごとのサブメニュー)。.cpp は相方の .h を見る。</summary>
		void AddClassItems(ContextMenu menu, string file)
		{
			if (project == null)
			{
				return;
			}
			List<ClassRenameTarget> targets;
			try
			{
				targets = ClassRename.FindTargets(FullPath(file), ProjectDir);
			}
			catch (Exception)
			{
				return;
			}
			if (targets.Count == 0)
			{
				return;
			}
			menu.Items.Add(new Separator());
			AddTargetItems(menu, "クラス名変更", targets, RenameClass);
			// エンジンが AngelScript に対応していないと分かったときは出さない(判定できないときは出す)。
			// .uproject のエンジンが変わることがあるので、覚えずにメニューを開くたびに見る。
			if (EngineInfo.GetAngelScriptSupport(project) != AngelScriptSupport.NotSupported)
			{
				AddTargetItems(menu, "AngelScript ラッパー作成", targets.Where(target => AngelScriptWrapper.CanWrap(target.Type)).ToList(), CreateAngelScriptWrapper);
			}
		}

		/// <summary>型が1つならその項目、複数なら型ごとのサブメニュー。なければ出さない。</summary>
		static void AddTargetItems(ContextMenu menu, string header, List<ClassRenameTarget> targets, Action<ClassRenameTarget> action)
		{
			if (targets.Count == 0)
			{
				return;
			}
			if (targets.Count == 1)
			{
				var target = targets[0];
				menu.Items.Add(ToolMenuItem(header, () => action(target)));
				return;
			}
			var parent = new MenuItem { Header = header };
			foreach (var item in targets)
			{
				var target = item;
				// _ はアクセスキーにならないように重ねる。
				parent.Items.Add(ToolMenuItem(target.Type.Name.Replace("_", "__"), () => action(target)));
			}
			menu.Items.Add(parent);
		}

		/// <summary>
		/// AngelScript のラッパーを作る。名前を入れて(初期値は AS_ を付けてプロジェクト名を除いた名前)、プロジェクトの Script の直下に作る。
		/// 作ったら一覧で Script を開いて、作ったファイルを選ぶ。
		/// </summary>
		void CreateAngelScriptWrapper(ClassRenameTarget target)
		{
			if (project == null)
			{
				return;
			}
			var baseName = target.Type.Name;
			var scriptDir = Path.Combine(ProjectDir, ScriptFolder);
			var request = new NewItemRequest
			{
				Title = "AngelScript ラッパー作成",
				NameLabel = "クラス名",
				DefaultName = AngelScriptWrapper.DefaultName(baseName, Path.GetFileNameWithoutExtension(project)),
				TargetDir = scriptDir,
				Preview = name => AngelScriptWrapper.Describe(name, baseName),
				Create = (name, template) => new List<string> { AngelScriptWrapper.Create(scriptDir, name, baseName) },
			};
			var dialog = new NewItemDialog(request) { Owner = this };
			if (dialog.ShowDialog() != true || dialog.Created == null || dialog.Created.Count == 0)
			{
				return;
			}
			var fileName = dialog.Created[0];
			Toast($"{ScriptFolder}\\{fileName} を作りました。", true);
			NavigateTo(ScriptFolder, fileName);
		}

		/// <summary>
		/// クラス名の変更。名前を入れ(ここで行うことをまとめ、使えない名前はダイアログの中に出す)、
		/// 変更する所の一覧を確認してから行う。結果はバッチ実行タブのログに出す。
		/// </summary>
		void RenameClass(ClassRenameTarget target)
		{
			if (project == null)
			{
				return;
			}
			if (job != null)
			{
				Toast("バッチの実行中はクラス名を変更できません。");
				return;
			}
			var projectDir = ProjectDir;
			ClassRenamePlan plan = null;
			var request = new NewItemRequest
			{
				Title = "クラス名変更",
				NameLabel = "新しいクラス名",
				DefaultName = target.Type.Name,
				TargetLabel = "ファイル",
				TargetDir = target.Header,
				OkText = "次へ",
				Create = (newName, template) =>
				{
					plan = ClassRename.Plan(projectDir, target, newName);
					return new List<string> { newName };
				},
			};
			var dialog = new NewItemDialog(request) { Owner = this };
			if (dialog.ShowDialog() != true || plan == null)
			{
				return;
			}

			var message = $"クラス名を {plan.OldName} から {plan.NewName} に変更します。テキストの書き換えは元に戻せません。Unreal Editor と Visual Studio を閉じてから実行してください。";
			if (plan.Warnings.Count > 0)
			{
				message += "\n\n" + string.Join("\n", plan.Warnings.Select(warning => "・" + warning));
			}
			var confirm = new ConfirmDialog("クラス名変更", message, plan.Describe(), "変更") { Owner = this };
			if (confirm.ShowDialog() != true)
			{
				return;
			}
			if (job != null)
			{
				Toast("バッチの実行中はクラス名を変更できません。");
				return;
			}

			var done = new List<string>();
			string failure = null;
			try
			{
				ClassRename.Apply(plan, done);
			}
			catch (Exception error)
			{
				failure = error.Message;
			}
			var label = $"クラス名変更 {plan.OldName} → {plan.NewName}";
			var logRows = new List<LogRow> { new LogRow(Now(), label, "system") };
			logRows.AddRange(done.Select(line => new LogRow(Now(), "  " + line, "system")));
			var renamedFiles = plan.FileRenames.Count > 0;
			if (failure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: 途中で止まりました: {failure}", "error"));
			}
			else
			{
				logRows.Add(new LogRow(Now(), renamedFiles
					? $"{label}: 終わりました。ファイル名を変えたので、VS プロジェクトを更新してください。"
					: $"{label}: 終わりました。", "system"));
			}
			AppendRows(logRows);

			// 名前を変えたファイルが表示中のフォルダにあれば、新しい名前を選ぶ。
			try
			{
				var listDir = FullPath(listPath);
				var selected = plan.FileRenames
					.Where(rename => FileOperations.SameDir(Path.GetDirectoryName(rename.Key), listDir) && File.Exists(Path.Combine(listDir, rename.Value)))
					.Select(rename => rename.Value)
					.ToArray();
				if (selected.Length > 0)
				{
					SetListSelection(selected);
				}
			}
			catch (Exception)
			{
			}
			RefreshExplorer();
			if (failure != null)
			{
				Toast(done.Count == 0
					? failure
					: $"クラス名の変更が途中で止まりました。変えた所はバッチ実行タブのログを確認してください: {failure}");
				return;
			}
			Toast(renamedFiles
				? $"クラス名を {plan.NewName} に変更しました。VS プロジェクトを更新してください。"
				: $"クラス名を {plan.NewName} に変更しました。", true);
		}

		/// <summary>
		/// モジュールの項目を足す。folder(相対パス)がプロジェクトかプラグインの Source なら「モジュール追加」。
		/// folder とその下に *.Build.cs があれば「モジュール名変更」(複数ならモジュールごとのサブメニュー)。
		/// </summary>
		void AddModuleItems(ContextMenu menu, string folder)
		{
			string full;
			bool sourceRoot;
			List<ModuleLocation> modules;
			try
			{
				full = FullPath(folder);
				sourceRoot = NewModule.IsSourceRoot(ProjectDir, full);
				modules = ModuleSearch.FindBelow(full);
			}
			catch (Exception)
			{
				return;
			}
			if (!sourceRoot && modules.Count == 0)
			{
				return;
			}
			menu.Items.Add(new Separator());
			if (sourceRoot)
			{
				menu.Items.Add(ToolMenuItem("モジュール追加", () => AddModule(folder)));
			}
			if (modules.Count == 0)
			{
				return;
			}
			const string header = "モジュール名変更";
			if (modules.Count == 1)
			{
				var module = modules[0];
				menu.Items.Add(ToolMenuItem(header, () => RenameModule(module)));
				return;
			}
			var parent = new MenuItem { Header = header };
			foreach (var module in modules)
			{
				var target = module;
				parent.Items.Add(ToolMenuItem(target.Name, () => RenameModule(target)));
			}
			menu.Items.Add(parent);
		}

		/// <summary>source(相対パス。プロジェクトかプラグインの Source)にモジュールを足す。</summary>
		void AddModule(string source)
		{
			if (project == null)
			{
				return;
			}
			var projectDir = ProjectDir;
			var projectFile = project;
			string sourceDir;
			try
			{
				sourceDir = FullPath(source);
			}
			catch (Exception error)
			{
				Toast(error.Message);
				return;
			}
			var descriptor = NewModule.DescriptorFor(projectDir, projectFile, sourceDir);
			var dialog = new NewModuleDialog(sourceDir, Path.GetFileName(descriptor),
				(moduleName, type, phase) => NewModule.Create(projectDir, projectFile, sourceDir, moduleName, type, phase)) { Owner = this };
			if (dialog.ShowDialog() != true || dialog.CreatedDir == null)
			{
				return;
			}
			var name = Path.GetFileName(dialog.CreatedDir);
			AppendRows(new[] { new LogRow(Now(), $"モジュール追加: {name}({source}、{Path.GetFileName(descriptor)} の Modules に追加)", "system") });
			if (string.Equals(source, listPath, StringComparison.OrdinalIgnoreCase))
			{
				SetListSelection(name);
			}
			RefreshExplorer();
			Toast($"モジュール {name} を作成しました。VS プロジェクトを更新してください。", true);
		}

		/// <summary>
		/// モジュール名の変更。名前を入れ(ここで行うことをまとめ、使えない名前はダイアログの中に出す)、
		/// 変更する所の一覧を確認してから行う。結果はバッチ実行タブのログに出す。
		/// </summary>
		void RenameModule(ModuleLocation module)
		{
			if (project == null)
			{
				return;
			}
			if (job != null)
			{
				Toast("バッチの実行中はモジュール名を変更できません。");
				return;
			}
			var projectDir = ProjectDir;
			var projectFile = project;
			ModuleRenamePlan plan = null;
			var request = new NewItemRequest
			{
				Title = "モジュール名変更",
				NameLabel = "新しいモジュール名",
				DefaultName = module.Name,
				TargetLabel = "モジュール",
				TargetDir = module.Dir,
				OkText = "次へ",
				Create = (newName, template) =>
				{
					plan = ModuleRename.Plan(projectDir, projectFile, module, newName);
					return new List<string> { newName };
				},
			};
			var dialog = new NewItemDialog(request) { Owner = this };
			if (dialog.ShowDialog() != true || plan == null)
			{
				return;
			}

			var message = $"モジュール名を {plan.OldName} から {plan.NewName} に変更します。テキストの書き換えは元に戻せません。Unreal Editor と Visual Studio を閉じてから実行してください。";
			if (plan.Warnings.Count > 0)
			{
				message += "\n\n" + string.Join("\n", plan.Warnings.Select(warning => "・" + warning));
			}
			var confirm = new ConfirmDialog("モジュール名変更", message, plan.Describe(), "変更") { Owner = this };
			if (confirm.ShowDialog() != true)
			{
				return;
			}
			if (job != null)
			{
				Toast("バッチの実行中はモジュール名を変更できません。");
				return;
			}

			var done = new List<string>();
			string failure = null;
			try
			{
				ModuleRename.Apply(plan, done);
			}
			catch (Exception error)
			{
				failure = error.Message;
			}
			var label = $"モジュール名変更 {plan.OldName} → {plan.NewName}";
			var logRows = new List<LogRow> { new LogRow(Now(), label, "system") };
			logRows.AddRange(done.Select(line => new LogRow(Now(), "  " + line, "system")));
			if (failure != null)
			{
				logRows.Add(new LogRow(Now(), $"{label}: 途中で止まりました: {failure}", "error"));
			}
			else
			{
				logRows.Add(new LogRow(Now(), $"{label}: 終わりました。Binaries と Intermediate を削除(クリーン)してから、VS プロジェクトを更新してください。", "system"));
			}
			AppendRows(logRows);

			// フォルダの名前を変えていたら、開いた状態と選択を付け替える。
			if (plan.NewDir != null && Directory.Exists(plan.NewDir))
			{
				RemapPath(plan.Relative(plan.Module.Dir), plan.Relative(plan.NewDir));
			}
			RefreshExplorer();
			if (failure != null)
			{
				Toast(done.Count == 0
					? failure
					: $"モジュール名の変更が途中で止まりました。変えた所はバッチ実行タブのログを確認してください: {failure}");
				return;
			}
			Toast($"モジュール名を {plan.NewName} に変更しました。クリーンしてから VS プロジェクトを更新してください。", true);
		}
	}
}
