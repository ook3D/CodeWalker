using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class DefragmentFormTests
{
    [Fact]
    public void DefragmentWindowFollowsTheThemeAndFitsItsControls() => StaThread.Run(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "cw-defragment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var explorer = new ExploreForm();
            _ = explorer.Handle;
            var rpf = RpfFile.CreateNew(directory, "test.rpf");
            var folder = new MainTreeFolder { Name = "root" };
            var item = new MainListItem(new MainTreeFolder { Name = "test.rpf", RpfFile = rpf, Parent = folder });
            Set(explorer, "CurrentFolder", folder);
            Set(explorer, "CurrentFiles", new List<MainListItem> { item });
            typeof(ExploreForm).GetProperty("EditMode")!.SetValue(explorer, true);
            var list = (ListView)typeof(ExploreForm).GetField("MainListView", Flags)!.GetValue(explorer)!;
            _ = list.Handle;
            list.VirtualListSize = 1;
            list.SelectedIndices.Add(0);

            Exception? failure = null;
            var seen = false;
            using var timer = new System.Windows.Forms.Timer { Interval = 200 };
            timer.Tick += (s, e) =>
            {
                var form = explorer.OwnedForms.FirstOrDefault(); //not Application.OpenForms, which tests on other threads change
                if (form == null) { return; }
                timer.Stop();
                try
                {
                    seen = true;
                    var shot = Environment.GetEnvironmentVariable("CW_DEFRAG_SHOT");
                    if (shot != null)
                    {
                        form.Controls.OfType<ProgressBar>().Single().Value = 400;
                        using var image = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        image.Save(shot);
                    }
                    if (AppTheme.Current is DarkTheme) { Assert.Equal(AppTheme.Current.RowBack, form.BackColor); }
                    Assert.All(form.Controls.Cast<Control>(), c => Assert.True(form.ClientRectangle.Contains(c.Bounds), c.Text));
                    Assert.All(form.Controls.OfType<Button>(), b => Assert.True(b.PreferredSize.Width <= b.Width, b.Text));
                }
                catch (Exception ex) { failure = ex; }
                finally { form.Close(); }
            };
            timer.Start();
            typeof(ExploreForm).GetMethod("DefragmentSelected", Flags)!.Invoke(explorer, null);
            Assert.Null(failure);
            Assert.True(seen);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    });

    [Fact]
    public void ProgressBarHasNoSunkenEdgeInTheDarkThemeAndGetsItBack() => StaThread.Run(() =>
    {
        using var plain = new ProgressBar();
        var native = ThemeNative.SetStaticEdge(plain.Handle, true); //as created by Windows
        using var form = new Form();
        var bar = new ProgressBar();
        form.Controls.Add(bar);
        _ = form.Handle;
        _ = bar.Handle;
        ThemeStyle.Apply(form, Theme.Get("Dark"));
        Assert.False(ThemeNative.SetStaticEdge(bar.Handle, false));
        ThemeStyle.Apply(form, Theme.Get("Windows"));
        Assert.Equal(native, ThemeNative.SetStaticEdge(bar.Handle, native));
    });

    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags)!.SetValue(target, value);
}
