using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace TelaUtil
{
    public sealed class ResolutionPreview : FrameworkElement
    {
        public int FullWidth = 2560, FullHeight = 1440, SelectedWidth = 2048, SelectedHeight = 1440;
        public event Action<int, int> Edited;
        Rect screen, selected;
        int drag;
        static Brush Brush(string hex) { return (SolidColorBrush)new BrushConverter().ConvertFromString(hex); }
        void Text(DrawingContext dc, string text, double size, Brush color, Point at)
        {
            dc.DrawText(new FormattedText(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, color, 1.0), at);
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double scale = Math.Min((ActualWidth - 44) / FullWidth, (ActualHeight - 34) / FullHeight);
            screen = new Rect((ActualWidth - FullWidth * scale) / 2, 12, FullWidth * scale, FullHeight * scale);
            selected = new Rect(screen.Left, screen.Top, Math.Min(SelectedWidth, FullWidth) * scale, Math.Min(SelectedHeight, FullHeight) * scale);
            var mint = Brush("#69E4D0");
            dc.DrawRectangle(Brush("#0E131D"), new Pen(Brush("#455167"), 1), screen);
            for (double x = screen.Left; x < screen.Right; x += 22) {
                dc.DrawLine(new Pen(Brush("#263243"), 0.7), new Point(x, screen.Top), new Point(x, screen.Bottom));
            }
            for (double y = screen.Top; y < screen.Bottom; y += 22) dc.DrawLine(new Pen(Brush("#263243"), 0.7), new Point(screen.Left, y), new Point(screen.Right, y));
            dc.DrawRectangle(Brush("#17353B"), new Pen(mint, 1.5), selected);
            var guide = new Pen(Brush("#2D5459"), 1) { DashStyle = DashStyles.Dash };
            dc.DrawLine(guide, new Point(selected.Left + selected.Width / 3, selected.Top), new Point(selected.Left + selected.Width / 3, selected.Bottom));
            dc.DrawLine(guide, new Point(selected.Left + 2 * selected.Width / 3, selected.Top), new Point(selected.Left + 2 * selected.Width / 3, selected.Bottom));
            dc.DrawLine(guide, new Point(selected.Left, selected.Top + selected.Height / 2), new Point(selected.Right, selected.Top + selected.Height / 2));
            if (selected.Width > 145 && selected.Height > 65) {
                Text(dc, SelectedWidth + " × " + SelectedHeight, 24, mint, new Point(selected.Left + 18, selected.Top + selected.Height / 2 - 22));
                Text(dc, "NOVA RESOLUÇÃO", 10, Brush("#A1C9C8"), new Point(selected.Left + 19, selected.Top + selected.Height / 2 + 11));
            }
            dc.DrawRoundedRectangle(mint, null, new Rect(selected.Right - 4, selected.Top + selected.Height / 2 - 15, 8, 30), 3, 3);
            dc.DrawRoundedRectangle(mint, null, new Rect(selected.Left + selected.Width / 2 - 15, selected.Bottom - 4, 30, 8), 3, 3);
            dc.DrawRectangle(mint, null, new Rect(selected.Right - 5, selected.Bottom - 5, 10, 10));
            Text(dc, FullWidth + " × " + FullHeight + " · referência original", 10, Brush("#91A0B7"), new Point(screen.Left, screen.Bottom + 8));
        }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            var p = e.GetPosition(this);
            bool right = Math.Abs(p.X - selected.Right) < 15 && p.Y >= selected.Top - 12 && p.Y <= selected.Bottom + 12;
            bool bottom = Math.Abs(p.Y - selected.Bottom) < 15 && p.X >= selected.Left - 12 && p.X <= selected.Right + 12;
            drag = (right ? 1 : 0) | (bottom ? 2 : 0);
            if (drag != 0) { CaptureMouse(); e.Handled = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (drag == 0) {
                bool right = Math.Abs(p.X - selected.Right) < 15 && p.Y >= selected.Top - 12 && p.Y <= selected.Bottom + 12;
                bool bottom = Math.Abs(p.Y - selected.Bottom) < 15 && p.X >= selected.Left - 12 && p.X <= selected.Right + 12;
                Cursor = right && bottom ? Cursors.SizeNWSE : right ? Cursors.SizeWE : bottom ? Cursors.SizeNS : Cursors.Arrow;
                return;
            }
            if ((drag & 1) != 0) SelectedWidth = Math.Max(640, Math.Min(FullWidth, (int)Math.Round((p.X - screen.Left) / screen.Width * FullWidth / 8) * 8));
            if ((drag & 2) != 0) SelectedHeight = Math.Max(480, Math.Min(FullHeight, (int)Math.Round((p.Y - screen.Top) / screen.Height * FullHeight)));
            InvalidateVisual();
            if (Edited != null) Edited(SelectedWidth, SelectedHeight);
        }
        protected override void OnMouseUp(MouseButtonEventArgs e) { drag = 0; ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { drag = 0; base.OnLostMouseCapture(e); }
    }
}
