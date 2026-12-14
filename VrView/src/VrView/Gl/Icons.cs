using Android.Graphics;
using VrView.Core;

namespace VrView.Gl;

/// <summary>
/// Line icons for the VR windows, drawn in a square box with two paints: a round-capped stroke and a fill
/// of the same color. Coordinates are fractions of the box (0..1), so every icon scales with its button.
/// </summary>
internal static class Icons
{
    public static void Draw(Canvas c, UiIcon icon, RectF b, Paint stroke, Paint fill)
    {
        float X(float f) => b.Left + f * b.Width();
        float Y(float f) => b.Top + f * b.Height();
        void Line(float x0, float y0, float x1, float y1) => c.DrawLine(X(x0), Y(y0), X(x1), Y(y1), stroke);
        void Poly(Paint p, params float[] xy)
        {
            using var path = new Android.Graphics.Path();
            path.MoveTo(X(xy[0]), Y(xy[1]));
            for (int i = 2; i < xy.Length; i += 2) path.LineTo(X(xy[i]), Y(xy[i + 1]));
            path.Close();
            c.DrawPath(path, p);
        }
        void Open(params float[] xy)
        {
            using var path = new Android.Graphics.Path();
            path.MoveTo(X(xy[0]), Y(xy[1]));
            for (int i = 2; i < xy.Length; i += 2) path.LineTo(X(xy[i]), Y(xy[i + 1]));
            c.DrawPath(path, stroke);
        }
        void Circle(float cx, float cy, float r, Paint p) => c.DrawCircle(X(cx), Y(cy), r * b.Width(), p);
        void Arc(float cx, float cy, float r, float start, float sweep) =>
            c.DrawArc(new RectF(X(cx - r), Y(cy - r), X(cx + r), Y(cy + r)), start, sweep, false, stroke);
        void Rect(float x0, float y0, float x1, float y1, Paint p, float radius = 0.06f) =>
            c.DrawRoundRect(new RectF(X(x0), Y(y0), X(x1), Y(y1)), radius * b.Width(), radius * b.Width(), p);
        void Label(string text, float cx, float cy, float size)
        {
            using var t = new Paint { AntiAlias = true, Color = fill.Color, TextAlign = Paint.Align.Center, TextSize = size * b.Height(), FakeBoldText = true };
            var fm = t.GetFontMetrics()!;
            c.DrawText(text, X(cx), Y(cy) - (fm.Ascent + fm.Descent) / 2, t);
        }
        // A bookmark ribbon between x0..x1.
        void Ribbon(float x0, float x1, float top, float bottom) =>
            Open(x0, bottom, x0, top, x1, top, x1, bottom, (x0 + x1) / 2, bottom - (bottom - top) * 0.25f, x0, bottom);
        // A speaker on the left half.
        void Speaker()
        {
            Poly(fill, 0.08f, 0.38f, 0.26f, 0.38f, 0.48f, 0.18f, 0.48f, 0.82f, 0.26f, 0.62f, 0.08f, 0.62f);
        }

        switch (icon)
        {
            case UiIcon.Play: Poly(fill, 0.25f, 0.12f, 0.88f, 0.5f, 0.25f, 0.88f); break;
            case UiIcon.Pause: Rect(0.2f, 0.14f, 0.4f, 0.86f, fill); Rect(0.6f, 0.14f, 0.8f, 0.86f, fill); break;
            case UiIcon.Previous: Rect(0.12f, 0.15f, 0.24f, 0.85f, fill, 0.03f); Poly(fill, 0.88f, 0.15f, 0.3f, 0.5f, 0.88f, 0.85f); break;
            case UiIcon.Next: Rect(0.76f, 0.15f, 0.88f, 0.85f, fill, 0.03f); Poly(fill, 0.12f, 0.15f, 0.7f, 0.5f, 0.12f, 0.85f); break;
            case UiIcon.Back10:
                Arc(0.5f, 0.55f, 0.36f, 200f, 300f);
                Poly(fill, 0.06f, 0.36f, 0.3f, 0.2f, 0.28f, 0.48f);
                Label("10", 0.5f, 0.56f, 0.36f);
                break;
            case UiIcon.Fwd10:
                Arc(0.5f, 0.55f, 0.36f, -20f, -300f);
                Poly(fill, 0.94f, 0.36f, 0.7f, 0.2f, 0.72f, 0.48f);
                Label("10", 0.5f, 0.56f, 0.36f);
                break;
            case UiIcon.Bookmarks: Ribbon(0.28f, 0.72f, 0.1f, 0.9f); break;
            case UiIcon.BookmarkAdd: Ribbon(0.12f, 0.5f, 0.1f, 0.9f); Line(0.62f, 0.5f, 0.94f, 0.5f); Line(0.78f, 0.34f, 0.78f, 0.66f); break;
            case UiIcon.BookmarkPrev: Ribbon(0.5f, 0.88f, 0.1f, 0.9f); Open(0.36f, 0.3f, 0.12f, 0.5f, 0.36f, 0.7f); break;
            case UiIcon.BookmarkNext: Ribbon(0.12f, 0.5f, 0.1f, 0.9f); Open(0.64f, 0.3f, 0.88f, 0.5f, 0.64f, 0.7f); break;
            case UiIcon.VolumeDown: Speaker(); Line(0.62f, 0.5f, 0.92f, 0.5f); break;
            case UiIcon.VolumeUp: Speaker(); Line(0.62f, 0.5f, 0.92f, 0.5f); Line(0.77f, 0.35f, 0.77f, 0.65f); break;
            case UiIcon.Recenter:
                Circle(0.5f, 0.5f, 0.3f, stroke);
                Circle(0.5f, 0.5f, 0.07f, fill);
                Line(0.5f, 0.04f, 0.5f, 0.2f); Line(0.5f, 0.8f, 0.5f, 0.96f); Line(0.04f, 0.5f, 0.2f, 0.5f); Line(0.8f, 0.5f, 0.96f, 0.5f);
                break;
            case UiIcon.Edit:
                Circle(0.25f, 0.75f, 0.13f, stroke); Circle(0.75f, 0.75f, 0.13f, stroke);
                Line(0.34f, 0.65f, 0.82f, 0.1f); Line(0.66f, 0.65f, 0.18f, 0.1f);
                break;
            case UiIcon.Library:
                Rect(0.1f, 0.1f, 0.44f, 0.44f, stroke); Rect(0.56f, 0.1f, 0.9f, 0.44f, stroke);
                Rect(0.1f, 0.56f, 0.44f, 0.9f, stroke); Rect(0.56f, 0.56f, 0.9f, 0.9f, stroke);
                break;
            case UiIcon.Format:
                // A panorama frame: the picture curves around the viewer.
                Open(0.08f, 0.22f, 0.5f, 0.32f, 0.92f, 0.22f, 0.92f, 0.78f, 0.5f, 0.68f, 0.08f, 0.78f, 0.08f, 0.22f);
                Poly(fill, 0.2f, 0.62f, 0.38f, 0.42f, 0.5f, 0.56f, 0.62f, 0.46f, 0.8f, 0.64f);
                break;
            case UiIcon.More: Circle(0.18f, 0.5f, 0.08f, fill); Circle(0.5f, 0.5f, 0.08f, fill); Circle(0.82f, 0.5f, 0.08f, fill); break;
            case UiIcon.Close: Line(0.2f, 0.2f, 0.8f, 0.8f); Line(0.8f, 0.2f, 0.2f, 0.8f); break;
            case UiIcon.Back: Open(0.62f, 0.15f, 0.28f, 0.5f, 0.62f, 0.85f); break;
            case UiIcon.Forward: Open(0.38f, 0.15f, 0.72f, 0.5f, 0.38f, 0.85f); break;
            case UiIcon.Reload: Arc(0.5f, 0.5f, 0.34f, -60f, 300f); Poly(fill, 0.86f, 0.06f, 0.88f, 0.38f, 0.58f, 0.26f); break;
            case UiIcon.Search: Circle(0.42f, 0.42f, 0.26f, stroke); Line(0.62f, 0.62f, 0.9f, 0.9f); break;
            case UiIcon.Keyboard:
                Rect(0.04f, 0.22f, 0.96f, 0.78f, stroke);
                for (int i = 0; i < 4; i++) Circle(0.2f + i * 0.2f, 0.4f, 0.035f, fill);
                Line(0.28f, 0.6f, 0.72f, 0.6f);
                break;
            case UiIcon.ScrollUp: Open(0.2f, 0.62f, 0.5f, 0.3f, 0.8f, 0.62f); break;
            case UiIcon.ScrollDown: Open(0.2f, 0.38f, 0.5f, 0.7f, 0.8f, 0.38f); break;
            case UiIcon.ZoomIn: Circle(0.42f, 0.42f, 0.28f, stroke); Line(0.63f, 0.63f, 0.9f, 0.9f); Line(0.28f, 0.42f, 0.56f, 0.42f); Line(0.42f, 0.28f, 0.42f, 0.56f); break;
            case UiIcon.ZoomOut: Circle(0.42f, 0.42f, 0.28f, stroke); Line(0.63f, 0.63f, 0.9f, 0.9f); Line(0.28f, 0.42f, 0.56f, 0.42f); break;
            case UiIcon.Star:
                Poly(stroke, 0.5f, 0.06f, 0.62f, 0.36f, 0.94f, 0.38f, 0.69f, 0.58f, 0.78f, 0.9f, 0.5f, 0.72f, 0.22f, 0.9f, 0.31f, 0.58f, 0.06f, 0.38f, 0.38f, 0.36f);
                break;
            case UiIcon.Fullscreen:
                Open(0.1f, 0.35f, 0.1f, 0.1f, 0.35f, 0.1f); Open(0.65f, 0.1f, 0.9f, 0.1f, 0.9f, 0.35f);
                Open(0.9f, 0.65f, 0.9f, 0.9f, 0.65f, 0.9f); Open(0.35f, 0.9f, 0.1f, 0.9f, 0.1f, 0.65f);
                break;
            case UiIcon.ExitFullscreen:
                Open(0.1f, 0.35f, 0.35f, 0.35f, 0.35f, 0.1f); Open(0.65f, 0.1f, 0.65f, 0.35f, 0.9f, 0.35f);
                Open(0.9f, 0.65f, 0.65f, 0.65f, 0.65f, 0.9f); Open(0.35f, 0.9f, 0.35f, 0.65f, 0.1f, 0.65f);
                break;
            case UiIcon.Videos:
                Rect(0.06f, 0.18f, 0.94f, 0.82f, stroke);
                Poly(fill, 0.4f, 0.34f, 0.66f, 0.5f, 0.4f, 0.66f);
                break;
            case UiIcon.Download: Line(0.5f, 0.08f, 0.5f, 0.64f); Open(0.26f, 0.42f, 0.5f, 0.66f, 0.74f, 0.42f); Line(0.14f, 0.9f, 0.86f, 0.9f); break;
            case UiIcon.Key:
                Circle(0.3f, 0.5f, 0.18f, stroke);
                Line(0.48f, 0.5f, 0.94f, 0.5f); Line(0.8f, 0.5f, 0.8f, 0.68f); Line(0.66f, 0.5f, 0.66f, 0.64f);
                break;
            case UiIcon.Phone: Rect(0.28f, 0.06f, 0.72f, 0.94f, stroke, 0.08f); Line(0.44f, 0.82f, 0.56f, 0.82f); break;
            case UiIcon.Viewer:
                // A headset seen from the front.
                Rect(0.06f, 0.26f, 0.94f, 0.74f, stroke, 0.14f);
                Circle(0.3f, 0.5f, 0.1f, fill); Circle(0.7f, 0.5f, 0.1f, fill);
                break;
            case UiIcon.Quality:
                Line(0.12f, 0.25f, 0.88f, 0.25f); Line(0.12f, 0.5f, 0.88f, 0.5f); Line(0.12f, 0.75f, 0.88f, 0.75f);
                Circle(0.34f, 0.25f, 0.08f, fill); Circle(0.68f, 0.5f, 0.08f, fill); Circle(0.46f, 0.75f, 0.08f, fill);
                break;
        }
    }
}
