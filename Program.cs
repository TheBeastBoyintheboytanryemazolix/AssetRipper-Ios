using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using Foundation;
using UIKit;
using UniformTypeIdentifiers;

UIApplication.Main(args, null, typeof(AppDelegate));

[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
}

[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
	[Export("window")]
	public UIWindow? Window { get; set; }

	[Export("scene:willConnectToSession:options:")]
	public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
	{
		Window = new UIWindow((UIWindowScene)scene) { RootViewController = new MainController() };
		Window.MakeKeyAndVisible();
	}
}

public class MainController : UIViewController, AssetRipper.Import.Logging.ILogger
{
	private readonly UILabel status = new() { Lines = 0, Text = "Pick a game folder or asset files.", TextAlignment = UITextAlignment.Center };
	private readonly List<UIButton> buttons = new();
	private readonly object logLock = new();
	private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.SystemBackground;
		// The app bundle is read-only on iOS, so keep temporary files elsewhere.
		LocalFileSystem.Instance.TemporaryDirectory = Path.Join(Path.GetTempPath(), "AssetRipper");
		Logger.Add(this);

		UIStackView stack = new() { Axis = UILayoutConstraintAxis.Vertical, Spacing = 20, TranslatesAutoresizingMaskIntoConstraints = false };
		stack.AddArrangedSubview(MakeButton("Export Unity project", false));
		stack.AddArrangedSubview(MakeButton("Export primary content", true));
		stack.AddArrangedSubview(status);
		View.AddSubview(stack);
		NSLayoutConstraint.ActivateConstraints(new[]
		{
			stack.CenterYAnchor.ConstraintEqualTo(View.CenterYAnchor),
			stack.LeadingAnchor.ConstraintEqualTo(View.LeadingAnchor, 24),
			stack.TrailingAnchor.ConstraintEqualTo(View.TrailingAnchor, -24),
		});
	}

	private UIButton MakeButton(string title, bool primary)
	{
		UIButton button = UIButton.FromType(UIButtonType.System);
		button.SetTitle(title, UIControlState.Normal);
		button.TouchUpInside += (_, _) => Pick(primary);
		buttons.Add(button);
		return button;
	}

	private void Pick(bool primary)
	{
		UIDocumentPickerViewController picker = new(new[] { UTTypes.Folder, UTTypes.Item }, false) { AllowsMultipleSelection = true };
		picker.DidPickDocumentAtUrls += (_, e) => Start(e.Urls, primary);
		PresentViewController(picker, true, null);
	}

	private void Start(NSUrl[] urls, bool primary)
	{
		SetBusy(true);
		// A large stack guards against deep recursion on big games.
		new Thread(() => Run(urls, primary), 8 * 1024 * 1024).Start();
	}

	private void Run(NSUrl[] urls, bool primary)
	{
		bool[] scoped = urls.Select(u => u.StartAccessingSecurityScopedResource()).ToArray();
		string message;
		try
		{
			FullConfiguration settings = new();
			ExportHandler handler = new(settings);
			GameData data = handler.LoadAndProcess(urls.Select(u => u.Path!).ToArray(), LocalFileSystem.Instance);
			if (!data.GameBundle.HasAnyAssetCollections())
			{
				message = "No Unity assets were found.";
			}
			else
			{
				string output = Path.Join(Documents, $"Ripped_{DateTime.Now:yyyyMMdd_HHmmss}");
				Directory.CreateDirectory(output);
				if (primary)
				{
					settings.ExportRootPath = output;
					PrimaryContentExporter.CreateDefault(data, settings).Export(data.GameBundle, settings, LocalFileSystem.Instance);
				}
				else
				{
					handler.Export(data, output, LocalFileSystem.Instance);
				}
				message = $"Done. Open Files > On My iPhone > AssetRipper > {Path.GetFileName(output)}";
			}
		}
		catch (Exception ex)
		{
			Log(LogType.Error, LogCategory.General, ex.ToString());
			message = $"Failed: {ex.Message}";
		}
		finally
		{
			for (int i = 0; i < urls.Length; i++)
			{
				if (scoped[i])
				{
					urls[i].StopAccessingSecurityScopedResource();
				}
			}
		}
		InvokeOnMainThread(() =>
		{
			status.Text = message;
			SetBusy(false);
		});
	}

	private void SetBusy(bool busy)
	{
		buttons.ForEach(b => b.Enabled = !busy);
		UIApplication.SharedApplication.IdleTimerDisabled = busy;
	}

	public void Log(LogType type, LogCategory category, string message)
	{
		lock (logLock)
		{
			File.AppendAllText(Path.Join(Documents, "AssetRipper.log"), $"{category}: {message}\n");
		}
		BeginInvokeOnMainThread(() => status.Text = message);
	}

	public void BlankLine(int numLines)
	{
	}
}
