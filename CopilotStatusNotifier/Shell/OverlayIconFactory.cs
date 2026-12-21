using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CopilotStatusNotifier;

internal sealed class OverlayIconFactory : IDisposable
{
    private readonly Dictionary<CopilotActivity, IntPtr> _icons = new();
    private bool _disposed;

    public IntPtr GetIcon(CopilotActivity activity)
    {
        if (activity == CopilotActivity.Idle)
        {
            return IntPtr.Zero;
        }

        if (_icons.TryGetValue(activity, out var icon))
        {
            return icon;
        }

        icon = CreateIcon(activity);
        _icons[activity] = icon;
        return icon;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var icon in _icons.Values)
        {
            if (icon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(icon);
            }
        }

        _icons.Clear();
    }

    private static IntPtr CreateIcon(CopilotActivity activity)
    {
        using var bitmap = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Color.Transparent);

        var backgroundColor = activity switch
        {
            CopilotActivity.Busy => Color.FromArgb(255, 0, 120, 212),
            CopilotActivity.WaitingForAnswer => Color.FromArgb(255, 135, 100, 184),
            CopilotActivity.WaitingForPermission => Color.FromArgb(255, 255, 193, 7),
            CopilotActivity.WaitingForAction => Color.FromArgb(255, 0, 151, 167),
            CopilotActivity.Succeeded => Color.FromArgb(255, 16, 124, 16),
            CopilotActivity.Cancelled => Color.FromArgb(255, 121, 119, 117),
            CopilotActivity.Failed => Color.FromArgb(255, 209, 52, 56),
            _ => Color.FromArgb(255, 96, 94, 92),
        };

        using (var backgroundBrush = new SolidBrush(backgroundColor))
        {
            if (activity == CopilotActivity.WaitingForPermission)
            {
                graphics.FillPolygon(backgroundBrush, new[]
                {
                    new PointF(8, 0.75f),
                    new PointF(15.25f, 14.5f),
                    new PointF(0.75f, 14.5f),
                });
            }
            else
            {
                graphics.FillEllipse(backgroundBrush, 0.5f, 0.5f, 15, 15);
            }
        }

        var foregroundColor = activity == CopilotActivity.WaitingForPermission
            ? Color.FromArgb(255, 64, 44, 0)
            : Color.White;
        using var foregroundPen = new Pen(foregroundColor, 1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        using var foregroundBrush = new SolidBrush(foregroundColor);

        switch (activity)
        {
            case CopilotActivity.Busy:
                graphics.FillEllipse(foregroundBrush, 3.5f, 7, 2, 2);
                graphics.FillEllipse(foregroundBrush, 7, 7, 2, 2);
                graphics.FillEllipse(foregroundBrush, 10.5f, 7, 2, 2);
                break;
            case CopilotActivity.WaitingForAnswer:
                DrawCenteredText(graphics, "?", foregroundBrush);
                break;
            case CopilotActivity.WaitingForPermission:
                graphics.DrawLine(foregroundPen, 8, 5, 8, 9.5f);
                graphics.FillEllipse(foregroundBrush, 7.1f, 11, 1.8f, 1.8f);
                break;
            case CopilotActivity.WaitingForAction:
                graphics.FillPolygon(foregroundBrush, new[]
                {
                    new PointF(3.25f, 2.25f),
                    new PointF(3.25f, 12.5f),
                    new PointF(6.0f, 9.75f),
                    new PointF(8.0f, 13.5f),
                    new PointF(10.25f, 12.5f),
                    new PointF(8.25f, 8.75f),
                    new PointF(12.5f, 8.75f),
                });
                break;
            case CopilotActivity.Failed:
                DrawCenteredText(graphics, "!", foregroundBrush);
                break;
            case CopilotActivity.Succeeded:
                graphics.DrawLines(foregroundPen, new[] { new PointF(3.5f, 8), new PointF(6.5f, 11), new PointF(12.5f, 4.5f) });
                break;
            case CopilotActivity.Cancelled:
                graphics.DrawLine(foregroundPen, 4, 8, 12, 8);
                break;
        }

        return bitmap.GetHicon();
    }

    private static void DrawCenteredText(Graphics graphics, string text, Brush brush)
    {
        using var font = new Font(FontFamily.GenericSansSerif, 10, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        graphics.DrawString(text, font, brush, new RectangleF(0, 0, 16, 16), format);
    }
}