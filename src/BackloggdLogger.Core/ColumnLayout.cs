namespace BackloggdLogger.Core;

// One list column, in pixels. Fixed keeps Width; flexible gets what its content needs while there is room, then a
// share of the spare width by Weight. It never goes under Min (or its content, when that is less) while there is
// room; when there isn't, optional columns are left out (width 0) and the others give up width down to Floor, the
// lowest ShrinkOrder first.
public readonly record struct ColumnSpec(int Width, int Weight, int Min, int Floor, int ShrinkOrder, int Content = int.MaxValue, bool Optional = false)
{
    public bool Flexible => Weight > 0;

    // The width held while there is room.
    public int Need => Math.Min(Min, Content);

    public static ColumnSpec Fixed(int width) => new(Math.Max(0, width), 0, 0, 0, 0);

    public static ColumnSpec Flex(int weight, int min, int floor, int shrinkOrder, int content = int.MaxValue, bool optional = false) =>
        new(0, Math.Max(1, weight), Math.Max(0, min), Math.Clamp(floor, 0, Math.Max(0, min)), shrinkOrder, content, optional);
}

public static class ColumnLayout
{
    // Column widths that add up to width exactly, as long as width holds the fixed columns and
    // the flexible columns' floors. Under that, the columns are wider than the list.
    public static int[] Fit(int width, IReadOnlyList<ColumnSpec> columns)
    {
        var widths = columns.Select(c => c.Flexible ? c.Need : c.Width).ToArray();
        var flexible = Enumerable.Range(0, columns.Count).Where(i => columns[i].Flexible).ToList();
        var room = width - columns.Where(c => !c.Flexible).Sum(c => c.Width);
        if (flexible.Count == 0)
        {
            if (widths.Length > 0 && room > 0) widths[^1] += room;
            return widths;
        }

        foreach (var i in flexible.Where(i => columns[i].Optional).OrderBy(i => columns[i].ShrinkOrder).ToList())
        {
            if (flexible.Sum(f => widths[f]) <= room) break;
            widths[i] = 0;
            flexible.Remove(i);
        }

        var short_ = flexible.Sum(i => widths[i]) - room;
        if (short_ > 0)
        {
            foreach (var i in flexible.OrderBy(i => columns[i].ShrinkOrder))
            {
                var take = Math.Clamp(widths[i] - columns[i].Floor, 0, short_);
                widths[i] -= take;
                short_ -= take;
            }
            return widths;
        }

        var content = flexible.Sum(i => (long)columns[i].Content);
        if (content <= room)
        {
            // Every text fits: what is left is spread by weight.
            var weight = flexible.Sum(i => columns[i].Weight);
            foreach (var i in flexible) widths[i] = columns[i].Content + (int)((room - content) * columns[i].Weight / weight);
        }
        else
        {
            // By weight, no column under its need or over its content: the share per weight that fills the room.
            double low = 0, high = room;
            int At(int i, double share) => (int)Math.Clamp(share * columns[i].Weight + 1e-6, widths[i], columns[i].Content);
            for (var step = 0; step < 50; step++)
            {
                var share = (low + high) / 2;
                if (flexible.Sum(i => Math.Clamp(share * columns[i].Weight, widths[i], columns[i].Content)) > room) high = share;
                else low = share;
            }
            foreach (var (i, w) in flexible.Select(i => (i, At(i, low))).ToList()) widths[i] = w;
        }
        // What rounding left over goes to the heaviest column (the first of them).
        widths[flexible.OrderByDescending(i => columns[i].Weight).First()] += room - flexible.Sum(i => widths[i]);
        return widths;
    }
}
