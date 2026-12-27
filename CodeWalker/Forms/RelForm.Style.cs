using CodeWalker.WinForms.Themes;
using FastColoredTextBoxNS;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the audio dat.rel editor
    public partial class RelForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            var dark = theme is DarkTheme;
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Menu(MainMenu);
            ViewerStyle.FileToolbar(MainToolbar, theme, NewButton, OpenButton, SaveButton);
            ViewerStyle.StatusBar(MainStatusStrip, theme);
            ViewerStyle.Tabs(MainTabControl);
            ViewerStyle.Fill(RelPropertyGrid);
            ViewerStyle.TextArea(MainTextBox, theme);

            //the search and synth controls stay where they are, the results take the rest of the page
            SearchTabPage.Padding = new Padding(0, SearchResultsGrid.Top, 0, 0);
            ViewerStyle.Fill(SearchResultsGrid);
            SynthsTabPage.Padding = new Padding(0, SynthTextBox.Top, 0, 0);
            SynthTextBox.BorderStyle = BorderStyle.None;
            ViewerStyle.Fill(SynthTextBox);
            LayoutSynthButtons();

            //an assembly error is underlined in red, which the dark theme would read as a syntax colour
            ((TextStyle)ErrorStyle).ForeBrush = dark ? new SolidBrush(theme.Warn) : Brushes.Red;

            StyleSynthChart(theme, dark);
        }

        //flat buttons need a margin before the edge of the now frameless page
        private void LayoutSynthButtons()
        {
            var gap = LogicalToDeviceUnits(4);
            var x = SynthsTabPage.ClientSize.Width - LogicalToDeviceUnits(8);
            foreach (var button in new[] { SynthStopButton, SynthPlayButton, SynthCopyXMLButton })
            {
                x -= button.Width;
                button.Left = x;
                x -= gap;
            }
            SynthsComboBox.Width = x - SynthsComboBox.Left;
        }

        private void StyleSynthChart(Theme theme, bool dark)
        {
            var line = dark ? theme.HeaderLine : Color.Black;
            SynthBufferChart.BackColor = dark ? theme.RowBack : Color.White;
            foreach (var area in SynthBufferChart.ChartAreas)
            {
                area.BackColor = dark ? theme.Field : Color.Empty;
                foreach (var axis in area.Axes)
                {
                    axis.LineColor = line;
                    axis.MajorGrid.LineColor = line;
                    axis.MajorTickMark.LineColor = line;
                    axis.LabelStyle.ForeColor = dark ? theme.TextDim : Color.Black;
                }
            }
            foreach (var legend in SynthBufferChart.Legends)
            {
                legend.BackColor = dark ? theme.RowBack : Color.Empty;
                legend.ForeColor = dark ? theme.Fore : Color.Black;
            }
        }
    }
}
