using PKForge.App.Services;
using SkiaSharp;

namespace PKForge.App.Views;

// The packs for the fingers: a shelf each, with what it can do on it. More packs than the
// screen holds: the shelves scroll under the finger (drag, flick or the thumb by the edge).
public sealed partial class SpritePackScreen
{
    private TouchBoard? _board;
    private PadFrame? _frame;
    private RowSheet? _sheet;

    private TouchBoard Board => _board ??= new(_canvas, Redraw) { Busy = () => _busyMenu || _isClosed };

    /// <summary>Where the shelves begin and end on the page (the 360-high model the lean sheet draws in).</summary>
    private const float ShelfTop = 54f, ShelfBottom = 354f, ShelfTall = 86f;

    private void PaintTouch(TouchArt a)
    {
        var s = new LeanSheet(a);
        var t = DialTone.Current;
        a.Ground();
        a.Title("Sprite packs", 62, 300);
        if (!string.IsNullOrEmpty(_note))
        {
            var (told, size) = TouchArt.Sized(_note, s.Width - 330);
            a.A.Text(told, s.Width - 16, 25, t.Rim, size, SKTextAlign.Right, t.Shade);
        }

        // The shelves share the screen, and past its foot they scroll: the whole page counts.
        // Each shelf keeps its own height however many packs there are: squeezed to fit the
        // twenty-plus of them, one ran into the next and nothing could be read.
        var pitch = ShelfTall;
        var sheet = _sheet ??= new RowSheet(_canvas.Dispatcher);
        var spread = s.V(360) / 360; // touch units for one of the page model's
        // The rail runs straight by the screen's edge: the sheet tells where it stands in touch
        // units, and the page's own End is told from its foot.
        var from = sheet.Lay(a, _packs.Count, s.V(ShelfTop), s.V(ShelfBottom), s.V(_packs.Count * pitch), _ => s.Width - 30, slim: false);
        // The sheet's answer is where its first row begins, in touch units; the page model's own
        // height is that, back through the spread. Scrolled down, the rows climb: told the other
        // way round (ShelfTop and the offset added), the thumb dragged down and the whole shelf went
        // down with it, off the page.
        var first = from / spread;
        RowSheet.Within(a, s.V(ShelfTop), s.V(ShelfBottom), c =>
        {
            var lean = new LeanSheet(c);
            for (var i = 0; i < _packs.Count; i++)
            {
                var y0 = first + i * pitch;
                if (y0 + pitch < ShelfTop || y0 > ShelfBottom) continue;
                Shelf(lean, i, y0, y0 + pitch - 6);
            }
        });
        // The finger takes the shelf itself: Para tells the page's own places, from its cut to
        // past its edge. Told in the screen's, the whole of it fell past the edge and nothing scrolled.
        sheet.Rail(a, s.Para(-20, s.Out, ShelfTop, ShelfBottom));
        a.Back(Close);
        _frame?.Paint(a);
    }

    private void Shelf(LeanSheet s, int index, float y0, float y1)
    {
        var (a, t, m) = (s.A, DialTone.Current, (y0 + y1) / 2);
        var card = Card(_packs[index]);
        var (pack, running) = (_packs[index], card.Progress is not null);
        s.Plate(-20, s.Out, y0, y1, TouchLook.Read, null);
        var x = MathF.Max(10, LeanSheet.Q(-20, m) + 16);

        // A few of its own pictures, at the size they were drawn or an exact multiple.
        var unit = a.Page.Unit;
        var shown = card.Samples.Take(4).ToList();
        foreach (var image in shown)
        {
            if (image is not null)
            {
                var room = MathF.Min(58 * unit / image.Width, s.V(y1 - y0 - 34) * unit / image.Height);
                var k = room >= 1 ? MathF.Floor(room) : room;
                var (w, h) = (image.Width * k / unit, image.Height * k / unit);
                a.Canvas.DrawImage(image, SKRect.Create(MathF.Round((x + 29 - w / 2) * unit) / unit, MathF.Round((s.V(m) + 24 - h) * unit) / unit, w, h), k >= 1 ? ChipArt.Nearest : ChipArt.Soft);
            }
            x += 62;
        }
        x += 12;
        var last = s.End(m) - 158;
        var cut = last - 119;
        var end = LeanSheet.Q(cut, m) - 16;
        var (name, size) = TouchArt.Sized(card.Name, end - x);
        a.Text(name, x, s.V(m) - 30, t.Rim, size, shade: t.Shade);
        var about = TouchArt.Words(card.About, end - x, 2);
        for (var i = 0; i < about.Count; i++) a.Text(about[i], x, s.V(m) - 9 + i * 14, TouchArt.Soft, shade: t.Shade);
        var y = s.V(m) + 27;
        if (card.Progress is { } part)
        {
            a.Text(ChipArt.Fit(card.ProgressText ?? "", end - x), x, y, t.Rim, shade: t.Shade);
            const float bar = 6;
            a.Rect(x, y + 10, end, y + 10 + bar, t.Line);
            a.Rect(x, y + 10, x + (end - x) * (float)part, y + 10 + bar, t.GlossTop);
        }
        else a.Text(ChipArt.Fit($"{card.StateText} · {card.Size}", end - x), x, y, t.ColdInk, shade: t.Shade);

        // Deleting stands left of the way on, away from the thumb.
        var (top, foot) = (m - 26, m + 26);
        var busy = _running is not null;
        if (!busy && pack.Installed) s.Act(cut, cut + 116, top, foot, "px_delete", "Delete", () => { _cursor = index; _ = DeleteAsync(); }, look: TouchLook.Red);
        // While the shelves scroll, the thumb owns the screen's edge: the way-on ends short of
        // its ground, so a touch on it is read as its own and never as the way-on's.
        var edge = _sheet is { Moves: true } ? s.End(m) - 40 : s.Out;
        var game = SpritePackDownloader.GamePack(pack.Name);
        var excluded = game is not null && VersionArtSetting.IsExcluded(game);
        if (!pack.Installed || running)
            s.Act(last, edge, top, foot, running ? null : "px_update", running ? "Stop" : excluded ? "Excluded" : "Download",
                busy && !running || excluded ? null : () => { _cursor = index; Primary(); },
                look: running ? TouchLook.Cold : excluded ? TouchLook.Off : TouchLook.Lit, large: true);
        // A game's shelf holds the switch for its art: lit, its Pokémon wear its own drawings;
        // off (excluded), they keep the modern art and nothing of the game is fetched. It stands
        // in whichever of the shelf's two slots its other action leaves free.
        if (game is not null)
        {
            var (x0, x1) = pack.Installed && !running ? (last, edge) : (cut, cut + 116);
            s.Act(x0, x1, top, foot, null, "Own art", () => ToggleExclude(index), look: excluded ? TouchLook.Off : TouchLook.Cold, on: !excluded);
        }
    }
}
