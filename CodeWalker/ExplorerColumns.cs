namespace CodeWalker
{
    //column widths of the explorer's details view: a wide list widens Name (up to a limit) and then Path (when shown),
    //a narrow one shrinks Path, Name, Type and Attributes, in that order, each down to a minimum, and only then scrolls
    public static class ExplorerColumns
    {
        public readonly record struct Widths(int Name, int Type, int Attributes, int Path);

        //scale converts logical pixels to device pixels; available and sizeWidth are already device pixels
        public static Widths Fit(int available, int sizeWidth, bool pathShown, Func<int, int> scale)
        {
            var name = scale(260);
            var type = scale(170);
            var attr = scale(150);
            var path = pathShown ? scale(320) : 0;
            var slack = available - (name + type + sizeWidth + attr + path);
            if (slack >= 0)
            {
                var extra = Math.Min(slack, scale(440) - name);
                name += extra;
                if (pathShown)
                {
                    path += slack - extra;
                }
            }
            else
            {
                var need = -slack;
                int Shrink(int width, int min)
                {
                    var d = Math.Min(need, width - scale(min));
                    need -= d;
                    return width - d;
                }
                if (pathShown)
                {
                    path = Shrink(path, 100);
                }
                name = Shrink(name, 160);
                type = Shrink(type, 110);
                attr = Shrink(attr, 90);
            }
            return new Widths(name, type, attr, path);
        }
    }
}
