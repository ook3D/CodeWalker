using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class FileGlyphsTests
{
    // the order of FileImageList16 in ExploreForm
    [Theory]
    [InlineData(0, FileTypeIcon.App)]
    [InlineData(1, FileTypeIcon.Folder)]
    [InlineData(2, FileTypeIcon.FolderOpen)]
    [InlineData(3, FileTypeIcon.Archive)]
    [InlineData(4, FileTypeIcon.File)]
    [InlineData(5, FileTypeIcon.TextFile)]
    [InlineData(6, FileTypeIcon.XmlFile)]
    [InlineData(7, FileTypeIcon.ImageFile)]
    [InlineData(8, FileTypeIcon.LinkFile)]
    [InlineData(9, FileTypeIcon.SystemFile)]
    [InlineData(10, FileTypeIcon.Application)]
    [InlineData(11, FileTypeIcon.Piece)]
    [InlineData(12, FileTypeIcon.Level)]
    [InlineData(13, FileTypeIcon.Script)]
    [InlineData(14, FileTypeIcon.Manifest)]
    [InlineData(15, FileTypeIcon.Movie)]
    [InlineData(16, FileTypeIcon.Image)]
    [InlineData(17, FileTypeIcon.Canvas)]
    [InlineData(18, FileTypeIcon.Animation)]
    [InlineData(19, FileTypeIcon.Collisions)]
    [InlineData(20, FileTypeIcon.Library)]
    [InlineData(21, FileTypeIcon.Process)]
    [InlineData(22, FileTypeIcon.Audio)]
    [InlineData(23, FileTypeIcon.AudioPlayback)]
    public void ImageIndexMapsToIcon(int index, FileTypeIcon expected)
    {
        Assert.Equal(expected, FileGlyphs.FromImageIndex(index));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void ImageIndexOutOfRangeMapsToFile(int index)
    {
        Assert.Equal(FileTypeIcon.File, FileGlyphs.FromImageIndex(index));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void EveryIconDrawsAtTheRequestedSize(int size)
    {
        StaThread.Run(() =>
        {
            foreach (var icon in Enum.GetValues<FileTypeIcon>())
            {
                var bitmap = FileGlyphs.Get(icon, size);
                Assert.NotNull(bitmap);
                Assert.Equal(new System.Drawing.Size(size, size), bitmap.Size);
            }
        });
    }
}
