using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Suiji
{
    public sealed class CaptureSession
    {
        private readonly List<CaptureWindow> windows = new List<CaptureWindow>();
        private readonly TaskCompletionSource<BitmapSource> completion = new TaskCompletionSource<BitmapSource>();
        private bool finished;
        public Task<BitmapSource> Start()
        {
            try
            {
                // Capture every monitor before showing any overlay, so overlays cannot appear in the image.
                foreach (var screen in Forms.Screen.AllScreens)
                {
                    var bounds = screen.Bounds;
                    using (var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (var graphics = Drawing.Graphics.FromImage(bitmap))
                            graphics.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
                        IntPtr handle = bitmap.GetHbitmap();
                        try
                        {
                            var image = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            image.Freeze();
                            windows.Add(new CaptureWindow(bounds, image, Complete));
                        }
                        finally { Native.DeleteGdiObject(handle); }
                    }
                }
                foreach (var window in windows) window.Show();
                Native.NativePoint cursor;
                Native.GetCursorPos(out cursor);
                var active = windows.Find(w => w.ScreenBounds.Contains(cursor.X, cursor.Y));
                if (active != null) { active.Activate(); active.Focus(); }
            }
            catch (Exception error) { foreach (var window in windows) window.Close(); completion.TrySetException(error); }
            return completion.Task;
        }
        public void Cancel() { Complete(null); }
        private void Complete(BitmapSource result)
        {
            if (finished) return;
            finished = true;
            foreach (var window in windows) window.Close();
            completion.TrySetResult(result);
        }
        public static Int32Rect PixelRect(Rect logical, double width, double height, int pixelWidth, int pixelHeight)
        {
            int x = Math.Max(0, Math.Min(pixelWidth - 1, (int)Math.Floor(logical.Left * pixelWidth / width)));
            int y = Math.Max(0, Math.Min(pixelHeight - 1, (int)Math.Floor(logical.Top * pixelHeight / height)));
            int right = Math.Max(x + 1, Math.Min(pixelWidth, (int)Math.Ceiling(logical.Right * pixelWidth / width)));
            int bottom = Math.Max(y + 1, Math.Min(pixelHeight, (int)Math.Ceiling(logical.Bottom * pixelHeight / height)));
            return new Int32Rect(x, y, right - x, bottom - y);
        }
    }

    internal sealed class CaptureWindow : Window
    {
        internal Drawing.Rectangle ScreenBounds;
        private readonly BitmapSource image;
        private readonly SelectionView view;
        private readonly Action<BitmapSource> done;
        private Point anchor;
        private bool selecting;
        internal CaptureWindow(Drawing.Rectangle bounds, BitmapSource source, Action<BitmapSource> callback)
        {
            ScreenBounds = bounds; image = source; done = callback;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            Topmost = true; Background = Brushes.Black; Cursor = Cursors.Cross;
            Left = bounds.X; Top = bounds.Y; Width = bounds.Width; Height = bounds.Height;
            view = new SelectionView(source); Content = view;
            SourceInitialized += delegate
            {
                Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0040);
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; done(null); } };
            MouseRightButtonUp += delegate { done(null); };
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                anchor = e.GetPosition(view); selecting = true; CaptureMouse(); view.Selection = new Rect(anchor, anchor); view.InvalidateVisual();
            };
            MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!selecting) return;
                Point position = e.GetPosition(view);
                position.X = Math.Max(0, Math.Min(view.ActualWidth, position.X));
                position.Y = Math.Max(0, Math.Min(view.ActualHeight, position.Y));
                view.Selection = new Rect(anchor, position); view.InvalidateVisual();
            };
            MouseLeftButtonUp += delegate
            {
                if (!selecting) return;
                selecting = false; ReleaseMouseCapture();
                if (view.Selection.Width < 3 || view.Selection.Height < 3) { view.Selection = Rect.Empty; view.InvalidateVisual(); return; }
                var crop = new CroppedBitmap(image, CaptureSession.PixelRect(view.Selection, view.ActualWidth, view.ActualHeight, image.PixelWidth, image.PixelHeight));
                crop.Freeze(); done(crop);
            };
        }
    }

    internal sealed class SelectionView : FrameworkElement
    {
        private readonly BitmapSource image;
        public Rect Selection = Rect.Empty;
        public SelectionView(BitmapSource source) { image = source; }
        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawImage(image, area);
            Geometry mask = new RectangleGeometry(area);
            if (!Selection.IsEmpty) mask = new CombinedGeometry(GeometryCombineMode.Exclude, mask, new RectangleGeometry(Selection));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(125, 0, 0, 0)), null, mask);
            if (!Selection.IsEmpty && Selection.Width > 0)
                dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(186, 218, 165)), 1.5), Selection);
            var typeface = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var text = new FormattedText("拖动选择截图区域     ·     Esc / 右键取消", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 14, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double left = Math.Max(16, (ActualWidth - text.Width) / 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(220, 35, 38, 34)), null, new Rect(left - 20, 28, text.Width + 40, 44), 12, 12);
            dc.DrawText(text, new Point(left, 39));
        }
    }
}
