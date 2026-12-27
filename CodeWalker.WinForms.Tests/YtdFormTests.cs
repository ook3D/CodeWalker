using System.Reflection;
using CodeWalker.Forms;
using CodeWalker.GameFiles;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class YtdFormTests
{
    [Fact]
    public void ListsTexturesAndSwitchesMipAndTab() => StaThread.Run(() =>
    {
        var dict = new TextureDictionary();
        dict.BuildFromTextureList([CreateTexture("zulu", 16, 8, 1), CreateTexture("alpha", 64, 32, 3)]);
        using var form = new YtdForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) };
        form.Show();

        form.LoadTexDict(dict, "test.ytd");

        var list = Field<ListView>(form, "TexturesListView");
        var picture = Field<PictureBox>(form, "SelTexturePictureBox");
        Assert.Equal(new[] { "alpha", "zulu" }, list.Items.Cast<ListViewItem>().Select(i => i.Text));
        Assert.Equal("64 x 32", list.Items[0].SubItems[1].Text);
        Assert.Equal(new Size(64, 32), picture.Image!.Size);

        var mip = Field<ComboBox>(form, "SelTextureMipCombo");
        Assert.Equal(new[] { "0: 64 x 32", "1: 32 x 16", "2: 16 x 8" }, mip.Items.Cast<string>());
        mip.SelectedIndex = 2;
        Assert.Equal(new Size(16, 8), picture.Image!.Size);

        Field<Button>(form, "DetailsTab").PerformClick();
        Assert.True(Field<PropertyGrid>(form, "DetailsPropertyGrid").Visible);
        Assert.False(picture.Visible);
        Field<Button>(form, "TextureTab").PerformClick();
        Assert.True(picture.Visible);
    });

    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static Texture CreateTexture(string name, ushort width, ushort height, byte levels)
    {
        var length = 0;
        for (int i = 0; i < levels; i++)
        {
            length += (width >> i) * (height >> i) * 4;
        }
        return new Texture
        {
            Name = name,
            NameHash = JenkHash.GenHash(name),
            Width = width,
            Height = height,
            Stride = (ushort)(width * 4),
            Levels = levels,
            Format = TextureFormat.D3DFMT_A8R8G8B8,
            Data = new TextureData { FullData = new byte[length] },
        };
    }
}
