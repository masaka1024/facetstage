using System.ComponentModel;

namespace FacetStage.Viewer;

/// <summary>One line that can also run from above to below, as on the back of a book: for a folded panel in the English window, where letters one below the other are hard to read.</summary>
internal sealed class TurnedLabel : Label
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsTurned
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!IsTurned)
        {
            base.OnPaint(e);
            return;
        }

        using var brush = new SolidBrush(ForeColor);
        using var middle = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center };
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        e.Graphics.TranslateTransform(Width, 0);
        e.Graphics.RotateTransform(90);
        e.Graphics.DrawString(Text, Font, brush, new RectangleF(0, 0, Height, Width), middle);
    }
}
