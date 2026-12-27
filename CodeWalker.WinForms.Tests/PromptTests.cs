using System;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class PromptTests
{
    private const string Caption = "Prompt test";

    private delegate bool WindowCallback(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(int thread, WindowCallback callback, IntPtr data);
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();

    //not Application.OpenForms: that is shared with the other test threads, and reading their forms from here throws or hangs
    private static Form? FindOnThisThread()
    {
        Form? found = null;
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            if (Control.FromHandle(window) is Form form && form.Text == Caption)
            {
                found = form;
            }
            return found == null;
        }, IntPtr.Zero);
        return found;
    }

    //answers the prompt once it is up
    private static string Ask(Action<Form> answer)
    {
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            var prompt = FindOnThisThread();
            if (prompt == null) return;
            timer.Stop();
            answer(prompt);
        };
        timer.Start();
        return Prompt.ShowDialog(null, "Enter a name:", Caption, "folder");
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Windows")]
    public void ThePromptIsThemedAndAnswersAsBefore(string name) => StaThread.Run(() =>
    {
        //loading the app sets ThemeSource, once: have that done with, or it can land on top of the one set here
        RuntimeHelpers.RunModuleConstructor(typeof(AppTheme).Module.ModuleHandle);
        var theme = Theme.Get(name);
        var source = Prompt.ThemeSource;
        Prompt.ThemeSource = () => theme;
        try
        {
            var back = Color.Empty;
            Assert.Equal("folder", Ask(f =>
            {
                back = f.BackColor;
                f.AcceptButton.PerformClick(); //what Enter does
            }));
            Assert.Equal(theme is DarkTheme, back != SystemColors.Control);
            Assert.Equal("", Ask(f => f.Controls.OfType<Button>().Single(b => b.Text == "Cancel").PerformClick()));
        }
        finally
        {
            Prompt.ThemeSource = source;
        }
    });
}
