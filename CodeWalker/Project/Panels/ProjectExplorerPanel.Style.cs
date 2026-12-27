using CodeWalker.GameFiles;
using CodeWalker.WinForms.Themes;
using CodeWalker.World;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    //the icons of the project tree rows
    public partial class ProjectExplorerPanel
    {
        private void InitTreeStyle()
        {
            ProjectTreeView.NodeImage = (n) => FileGlyphs.Get(NodeIcon(n), LogicalToDeviceUnits(16));
            //names that do not fit end in an ellipsis
            ProjectTreeView.NodeMouseHover += (s, e) =>
            {
                if (e.Node != null) e.Node.ToolTipText = e.Node.Text;
            };
        }

        private static FileTypeIcon NodeIcon(TreeNode node)
        {
            switch (node.Tag)
            {
                case ProjectFile: return FileTypeIcon.Canvas;
                case YmapFile: return FileTypeIcon.Level;
                case YtypFile: return FileTypeIcon.Manifest;
                case YbnFile: return FileTypeIcon.Collisions;
                case YndFile:
                case TrainTrack: return FileTypeIcon.Script;
                case YnvFile:
                case YmtFile: return FileTypeIcon.SystemFile;
                case RelFile: return FileTypeIcon.Audio;
                case YdrFile:
                case YddFile:
                case YftFile: return FileTypeIcon.Piece;
                case YtdFile: return FileTypeIcon.Image;
            }
            if (node.Nodes.Count > 0) return node.IsExpanded ? FileTypeIcon.FolderOpen : FileTypeIcon.Folder;
            return (node.Tag == null) ? FileTypeIcon.File : FileTypeIcon.Piece;
        }
    }
}
