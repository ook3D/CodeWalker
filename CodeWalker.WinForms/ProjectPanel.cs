using CodeWalker.WinForms.Themes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace CodeWalker.Project
{
    public class ProjectPanel : DockContent
    {
        private bool designSizeKept;

        //a panel docked smaller than it was designed scrolls, instead of its anchored controls piling up;
        //panels whose content resizes or scrolls by itself turn this off
        protected virtual bool ScrollsWhenSmall => true;

        //either of these comes before the dock gives the panel its size
        protected override void OnParentChanged(EventArgs e)
        {
            KeepDesignSize();
            base.OnParentChanged(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            KeepDesignSize();
            base.OnHandleCreated(e);
        }

        private void KeepDesignSize()
        {
            if (designSizeKept || !ScrollsWhenSmall)
            {
                return;
            }
            designSizeKept = true;
            MinimumSize = Size.Empty; //it would be cut off by the pane without scroll bars
            AutoScroll = true;
            AutoScrollMinSize = ClientSize; //already autoscaled by InitializeComponent
        }
    }


    public class ProjectFloatWindow : FloatWindow
    {
        public ProjectFloatWindow(DockPanel dockPanel, DockPane pane)
            : base(dockPanel, pane)
        {
            Init(dockPanel, pane);
            this.CentreOn(dockPanel); //no bounds given, eg. floated by double click
        }

        public ProjectFloatWindow(DockPanel dockPanel, DockPane pane, Rectangle bounds)
            : base(dockPanel, pane, bounds)
        {
            Init(dockPanel, pane);
        }

        private void Init(DockPanel dockPanel, DockPane pane)
        {
            FormBorderStyle = FormBorderStyle.Sizable;

            //trying to set float window tab strip location to the top... for some reason it defaults to bottom!
            //var t = this;
            //if (pane != null)
            //{
            //    pane.DockState = DockState.Document;
            //}
            //if (dockPanel != null)
            //{
            //    dockPanel.DocumentTabStripLocation = DocumentTabStripLocation.Top;
            //}
            //if (DockPanel != null)
            //{
            //    DockPanel.DocumentTabStripLocation = DocumentTabStripLocation.Top;
            //}
        }
    }
    public class ProjectFloatWindowFactory : DockPanelExtender.IFloatWindowFactory
    {
        private readonly Theme theme;

        public ProjectFloatWindowFactory(Theme theme)
        {
            this.theme = theme;
        }

        public FloatWindow CreateFloatWindow(DockPanel dockPanel, DockPane pane, Rectangle bounds)
        {
            return Themed(new ProjectFloatWindow(dockPanel, pane, bounds));
        }

        public FloatWindow CreateFloatWindow(DockPanel dockPanel, DockPane pane)
        {
            return Themed(new ProjectFloatWindow(dockPanel, pane));
        }

        private FloatWindow Themed(FloatWindow window)
        {
            ThemeNative.Apply(window, theme); //title bar
            return window;
        }
    }
}
