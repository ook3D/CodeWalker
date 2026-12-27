using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    public partial class GenericForm : Form
    {

        private string fileName = string.Empty;
        public string FileName
        {
            get { return fileName; }
            set
            {
                fileName = value;
                UpdateFormTitle();
            }
        }
        public string FilePath { get; set; } = string.Empty;

        ExploreForm ExploreForm;
        object? CurrentFile;


        public GenericForm(ExploreForm exploreForm)
        {
            ExploreForm = exploreForm;
            InitializeComponent();
            ApplyViewerStyle(AppTheme.Current);
        }


        public void LoadFile(object? file, RpfFileEntry? fileEntry)
        {
            CurrentFile = file;

            DetailsPropertyGrid.SelectedObject = file;

            fileName = fileEntry?.Name ?? string.Empty;

            UpdateFormTitle();
        }


        private void UpdateFormTitle()
        {
            Text = fileName + " - File Inspector - CodeWalker by dexyfex";
        }

    }
}
