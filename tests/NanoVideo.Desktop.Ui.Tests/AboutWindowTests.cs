using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class AboutWindowTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("NanoVideo-about-");

    [AvaloniaFact]
    public void WelcomeKeepsSearchAndOwnsOneAboutWindow()
    {
        var main = new StudioHost(directory.FullName).Create(welcome: true);
        try
        {
            main.Show();
            var welcome = Assert.IsType<WelcomeWindow>(Assert.Single(main.OwnedWindows));
            welcome.Filter.Text = "project";
            Dispatcher.UIThread.RunJobs();
            Click(welcome, welcome.AboutButton);
            var about = Assert.IsType<AboutWindow>(Assert.Single(welcome.OwnedWindows));
            Click(welcome, welcome.AboutButton);
            Assert.Same(about, Assert.Single(welcome.OwnedWindows));
            WindowHeaderAssertions.Check(about);
            var header = Assert.Single(about.GetVisualDescendants().OfType<WindowHeader>());
            foreach (var insets in new[] { new Thickness(76, 0, 12, 0), new Thickness(12, 0, 148, 0) })
            {
                header.TitleBar.Margin = insets;
                about.UpdateLayout();
                var center = header.Caption.TranslatePoint(new Point(header.Caption.Bounds.Width / 2, 0), about)!.Value;
                Assert.InRange(Math.Abs(center.X - about.Bounds.Width / 2), 0, 1);
            }
            Assert.Equal("project", welcome.Filter.Text);
            welcome.Close();
            Assert.False(about.IsVisible);
            Assert.True(main.IsVisible);
        }
        finally
        {
            main.Close();
        }
    }

    [AvaloniaFact]
    public async Task HelpShowsCurrentBuildAndUpdatesTheOpenWindowInEveryLanguage()
    {
        var original = UiLanguage.Current;
        var main = new StudioHost(directory.FullName).Create();
        try
        {
            main.Show();
            var help = Assert.Single(main.MenuBar.Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("Help")));
            var item = Assert.Single(help.Items.OfType<MenuItem>());
            var command = Assert.Single(main.Commands, action => action.Id == "About").Command;
            Assert.Same(command, item.Command);
            Assert.True(command.CanExecute(null));
            command.Execute(null);
            var about = Assert.IsType<AboutWindow>(Assert.Single(main.OwnedWindows));
            command.Execute(null);
            Assert.Same(about, Assert.Single(main.OwnedWindows));
            var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            Assert.IsType<Bitmap>(about.ApplicationIcon.Source);
            Assert.Equal("NanoVideo", about.ProductName.Text);
            Assert.Equal(version, about.ProductVersion.Text);
            Assert.Equal($"Copyright © {DateTime.Now.Year} yosymph.org.", about.CopyrightNotice.Text);
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Dispatcher.UIThread.RunJobs();
                about.UpdateLayout();
                Assert.Equal(pack.Strings["About"], item.Header);
                Assert.Equal(pack.Strings["AboutTitle"], about.Title);
                Assert.Equal(pack.Strings["AboutVersion"], about.VersionLabel.Text);
                Assert.Equal(pack.Strings["Close"], about.CloseButton.Content);
                Assert.Equal(pack.Strings["AboutLicense"], about.License.Text);
                Assert.Contains("GPLv3", about.License.Text);
                Assert.InRange(Math.Abs(about.VersionLabel.Bounds.Center.Y - about.ProductVersion.Bounds.Center.Y), 0, 1);
                Assert.True(about.ProductVersion.Bounds.Width >= about.ProductVersion.TextLayout.Width);
                Assert.True(about.ProductVersion.Bounds.Height >= about.ProductVersion.TextLayout.Height);
            }

            about.ProductVersion.SelectAll();
            about.ProductVersion.Copy();
            Assert.Equal(version, await about.Clipboard!.TryGetTextAsync());
            about.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Empty(main.OwnedWindows);
            command.Execute(null);
            var reopened = Assert.IsType<AboutWindow>(Assert.Single(main.OwnedWindows));
            Assert.NotSame(about, reopened);
            Dispatcher.UIThread.RunJobs();
            Click(reopened, reopened.CloseButton);
            Assert.Empty(main.OwnedWindows);
        }
        finally
        {
            main.Close();
            UiLanguage.Use(original);
        }
    }

    private static void Click(Window window, Button button)
    {
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    public void Dispose() => directory.Delete(true);
}
