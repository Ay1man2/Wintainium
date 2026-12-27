using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Wintainium.App.Ui;

/// <summary>Tags side by side on one line. The ones that don't fit are left out and counted at the end ("+2").</summary>
public sealed class TagLine : Panel
{
    private const double Gap = 5;

    private int shown;
    private double shownWidth;
    private int hidden;

    public TagLine() => ClipToBounds = true;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }

        // a row that scrolls into view gets the panel of one that left, so the count has to be drawn again
        // whenever its number or its place differs
        int fit = Fit(availableSize.Width);
        int left = InternalChildren.Count - fit;
        double tags = WidthOf(fit);
        if (left != hidden || tags != shownWidth)
        {
            InvalidateVisual();
        }

        (shown, shownWidth, hidden) = (fit, tags, left);
        double width = tags + MoreWidth(left);
        double height = InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max();
        return new Size(Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            UIElement c = InternalChildren[i];

            // a tag that doesn't fit goes where nothing is drawn or clicked
            c.Arrange(new Rect(i < shown ? x : -10000, 0, c.DesiredSize.Width, finalSize.Height));
            x += c.DesiredSize.Width + Gap;
        }

        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (More(hidden) is FormattedText more)
        {
            dc.DrawText(more, new Point(shownWidth + Gap, (ActualHeight - more.Height) / 2));
        }
    }

    /// <summary>How many tags fit, with room for the count when some don't. The first one, the source, always shows.</summary>
    private int Fit(double available)
    {
        int n = InternalChildren.Count;
        while (n > 1 && WidthOf(n) + MoreWidth(InternalChildren.Count - n) > available)
        {
            n--;
        }

        return n;
    }

    private double WidthOf(int count) =>
        InternalChildren.Cast<UIElement>().Take(count).Sum(c => c.DesiredSize.Width) + (Math.Max(0, count - 1) * Gap);

    private double MoreWidth(int count) => More(count) is FormattedText t ? t.Width + Gap : 0;

    private FormattedText? More(int count) => count <= 0 ? null : new FormattedText(
        $"+{count}",
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        12,
        Palette.Muted,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
