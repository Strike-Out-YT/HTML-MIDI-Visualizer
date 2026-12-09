using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MidiVisualizer;

public enum VisualStyle
{
    Rainbow,
    Solid,
    SolidParticles,
    Rgb,
    RgbParticles,
    Fire,
    Lightning
}

public enum KeyStyle
{
    Original,
    Tapered,
    ThinTapered
}

public sealed class VisualizerControl : FrameworkElement
{
    private const int MinMidiNote = 21;
    private const int MaxMidiNote = 108;
    private const int WhiteKeyCount = 52;
    private const double WhiteKeyHeight = 46;

    private readonly List<NoteBlock> _activeNotes = new();
    private readonly Dictionary<int, NoteBlock> _mouseHeldNotes = new();
    private readonly Random _rng = new();
    private double _hue;
    private DateTime _lastFrame = DateTime.UtcNow;

    public VisualStyle VisualStyle { get; set; } = VisualStyle.Rainbow;
    public Color SolidColor { get; set; } = Colors.Red;
    public double RgbSpeed { get; set; } = 1.0;
    public KeyStyle KeyStyle { get; set; } = KeyStyle.Original;
    public bool ShowKeys { get; set; } = true;
    public bool IsTransparent { get; set; }
    public SoundEngine? SoundEngine { get; set; }

    public VisualizerControl()
    {
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            _lastFrame = DateTime.UtcNow;
            CompositionTarget.Rendering += OnRendering;
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    public void NoteOn(int midiNote, int velocity, bool playAudio = true)
    {
        if (midiNote < MinMidiNote || midiNote > MaxMidiNote) return;
        _activeNotes.Add(new NoteBlock(midiNote, velocity, VisualStyle, SolidColor, _hue, ActualHeight, this, _rng));
        if (playAudio) SoundEngine?.NoteOn(midiNote, velocity);
    }

    public void NoteOff(int midiNote, bool playAudio = true)
    {
        foreach (var block in _activeNotes)
        {
            if (block.Note == midiNote && block.Held)
                block.Held = false;
        }
        if (playAudio) SoundEngine?.NoteOff(midiNote);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        double dt = Math.Clamp((now - _lastFrame).TotalSeconds * 60.0, 0.25, 3.0);
        _lastFrame = now;

        if (VisualStyle is VisualStyle.Rgb or VisualStyle.RgbParticles)
        {
            _hue = (_hue + RgbSpeed * dt) % 360.0;
        }

        for (int i = _activeNotes.Count - 1; i >= 0; i--)
        {
            var block = _activeNotes[i];
            block.Update(dt, _rng, this);
            if (block.Y + block.Height < 0 || block.Age > 240)
            {
                _activeNotes.RemoveAt(i);
            }
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        if (!IsTransparent)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x1B)), null, new Rect(0, 0, w, h));
        }
        else
        {
            // Hit-testable transparent background
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        }

        foreach (var block in _activeNotes)
        {
            block.Draw(dc, _hue, SolidColor, _rng);
        }

        if (ShowKeys)
        {
            DrawPiano(dc, w, h);
        }
    }

    private void DrawPiano(DrawingContext dc, double width, double height)
    {
        double whiteW = GetWhiteKeyWidth(width);
        double blackW = GetBlackKeyWidth(width);
        double whiteX = GetKeyboardOffset(width);
        double blackH = WhiteKeyHeight * 0.64;
        double top = height - WhiteKeyHeight;

        var keyBorder = new Pen(new SolidColorBrush(Color.FromRgb(0x45, 0x45, 0x55)), 1);

        // White keys
        for (int note = MinMidiNote; note <= MaxMidiNote; note++)
        {
            if (IsBlackKey(note)) continue;

            bool isHeld = IsNoteHeld(note);
            Brush fill = isHeld
                ? new SolidColorBrush(Color.FromRgb(0xB8, 0xB4, 0xFF))
                : new LinearGradientBrush(
                    Color.FromRgb(0xFF, 0xFF, 0xFF),
                    Color.FromRgb(0xE2, 0xE2, 0xEA),
                    90);

            if (KeyStyle == KeyStyle.Original)
            {
                dc.DrawRoundedRectangle(fill, keyBorder, new Rect(whiteX, top, whiteW, WhiteKeyHeight), 0, 0);
            }
            else
            {
                dc.DrawRectangle(fill, keyBorder, new Rect(whiteX, top, whiteW, WhiteKeyHeight));
                dc.DrawRectangle(fill, null, new Rect(whiteX + blackW / 2.0, top, whiteW - blackW, blackH));
            }

            whiteX += whiteW;
        }

        // Black keys
        var blackBrush = new LinearGradientBrush(
            Color.FromRgb(0x2E, 0x2E, 0x38),
            Color.FromRgb(0x0B, 0x0B, 0x10),
            90);
        var blackHeldBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0x63, 0xFF));

        for (int note = MinMidiNote; note <= MaxMidiNote; note++)
        {
            if (!IsBlackKey(note)) continue;

            double x = GetNoteXPosition(note, width);
            bool isHeld = IsNoteHeld(note);
            dc.DrawRoundedRectangle(
                isHeld ? blackHeldBrush : blackBrush,
                null,
                new Rect(x, top, blackW, blackH),
                1.5, 1.5);
        }
    }

    private bool IsNoteHeld(int note)
    {
        foreach (var b in _activeNotes)
        {
            if (b.Note == note && b.Held) return true;
        }
        return false;
    }

    internal double GetWhiteKeyWidth(double canvasWidth)
    {
        double baseW = canvasWidth / WhiteKeyCount;
        return KeyStyle == KeyStyle.ThinTapered ? baseW * 0.95 : baseW;
    }

    internal double GetBlackKeyWidth(double canvasWidth) => GetWhiteKeyWidth(canvasWidth) * 0.6;

    internal double GetKeyboardOffset(double canvasWidth)
    {
        if (KeyStyle == KeyStyle.ThinTapered)
            return (canvasWidth - GetWhiteKeyWidth(canvasWidth) * WhiteKeyCount) / 2.0;
        return 0;
    }

    internal static bool IsBlackKey(int midiNote)
    {
        int mod = midiNote % 12;
        return mod is 1 or 3 or 6 or 8 or 10;
    }

    internal double GetNoteXPosition(int midiNote, double canvasWidth)
    {
        int whiteIndex = 0;
        for (int i = MinMidiNote; i < midiNote; i++)
        {
            if (!IsBlackKey(i)) whiteIndex++;
        }

        if (IsBlackKey(midiNote))
        {
            int prevWhite = midiNote - 1;
            while (IsBlackKey(prevWhite)) prevWhite--;
            double whitePos = GetNoteXPosition(prevWhite, canvasWidth);
            return whitePos + GetWhiteKeyWidth(canvasWidth) - GetBlackKeyWidth(canvasWidth) / 2.0;
        }

        return GetKeyboardOffset(canvasWidth) + whiteIndex * GetWhiteKeyWidth(canvasWidth);
    }

    internal double GetNoteWidth(int midiNote, double canvasWidth) =>
        IsBlackKey(midiNote) ? GetBlackKeyWidth(canvasWidth) : GetWhiteKeyWidth(canvasWidth);

    // Mouse click-to-play support for testing without a physical MIDI keyboard
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        if (ShowKeys && pos.Y >= ActualHeight - WhiteKeyHeight)
        {
            int? note = HitTestPianoKey(pos);
            if (note.HasValue)
            {
                CaptureMouse();
                NoteOn(note.Value, 100);
                _mouseHeldNotes[0] = _activeNotes[^1];
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mouseHeldNotes.TryGetValue(0, out var block))
        {
            NoteOff(block.Note);
            _mouseHeldNotes.Remove(0);
        }
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private int? HitTestPianoKey(Point pos)
    {
        double w = ActualWidth;
        double blackH = WhiteKeyHeight * 0.64;
        double top = ActualHeight - WhiteKeyHeight;

        // Check black keys first
        if (pos.Y <= top + blackH)
        {
            double blackW = GetBlackKeyWidth(w);
            for (int note = MinMidiNote; note <= MaxMidiNote; note++)
            {
                if (!IsBlackKey(note)) continue;
                double x = GetNoteXPosition(note, w);
                if (pos.X >= x && pos.X <= x + blackW) return note;
            }
        }

        // Check white keys
        double whiteW = GetWhiteKeyWidth(w);
        double whiteX = GetKeyboardOffset(w);
        for (int note = MinMidiNote; note <= MaxMidiNote; note++)
        {
            if (IsBlackKey(note)) continue;
            if (pos.X >= whiteX && pos.X <= whiteX + whiteW) return note;
            whiteX += whiteW;
        }

        return null;
    }

    internal static Color HslToColor(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = l - c / 2.0;

        double r1, g1, b1;
        if (h < 60) { r1 = c; g1 = x; b1 = 0; }
        else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
        else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
        else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        return Color.FromRgb(
            (byte)Math.Clamp((r1 + m) * 255, 0, 255),
            (byte)Math.Clamp((g1 + m) * 255, 0, 255),
            (byte)Math.Clamp((b1 + m) * 255, 0, 255));
    }

    private sealed class Particle
    {
        private double _x;
        private double _y;
        private readonly double _vx;
        private readonly double _vy;
        private double _size;
        private readonly Color _color;
        private readonly string _type;

        public double Life { get; private set; } = 1.0;

        public Particle(double x, double y, Color color, string type, Random rng)
        {
            _x = x;
            _y = y;
            _vx = (rng.NextDouble() - 0.5) * 2.2;
            _vy = -rng.NextDouble() * 2.2 - 1.0;
            _size = rng.NextDouble() * 3.0 + 2.0;
            _color = color;
            _type = type;
        }

        public void Update(double dt)
        {
            _x += _vx * dt;
            _y += _vy * dt;
            _size *= Math.Pow(0.96, dt);
            Life -= 0.03 * dt;
        }

        public void Draw(DrawingContext dc, Random rng)
        {
            byte alpha = (byte)Math.Clamp(Life * 255, 0, 255);
            var col = Color.FromArgb(alpha, _color.R, _color.G, _color.B);

            if (_type == "lightning")
            {
                var pen = new Pen(new SolidColorBrush(col), 1.5);
                dc.DrawLine(pen, new Point(_x, _y), new Point(_x + (rng.NextDouble() - 0.5) * 12, _y - 10));
            }
            else
            {
                dc.DrawEllipse(new SolidColorBrush(col), null, new Point(_x, _y), _size, _size);
            }
        }
    }

    private sealed class NoteBlock
    {
        public int Note { get; }
        public double X { get; private set; }
        public double Y { get; private set; }
        public double Width { get; private set; }
        public double Height { get; private set; }
        public bool Held { get; set; } = true;
        public double Age { get; private set; }

        private readonly VisualStyle _style;
        private readonly List<Particle> _particles = new();

        public NoteBlock(int note, int velocity, VisualStyle style, Color solidColor, double hue, double canvasHeight, VisualizerControl owner, Random rng)
        {
            Note = note;
            _style = style;
            double w = owner.ActualWidth;
            X = owner.GetNoteXPosition(note, w);
            Width = owner.GetNoteWidth(note, w);
            Height = 20;
            Y = canvasHeight - WhiteKeyHeight;

            if (style is VisualStyle.SolidParticles or VisualStyle.RgbParticles or VisualStyle.Fire or VisualStyle.Lightning)
            {
                string type = style == VisualStyle.Fire ? "fire" : style == VisualStyle.Lightning ? "lightning" : "burst";
                Color pColor = GetBlockColor(style, solidColor, hue, rng);
                for (int i = 0; i < 10; i++)
                {
                    _particles.Add(new Particle(X + Width / 2.0, Y, pColor, type, rng));
                }
            }
        }

        public void Update(double dt, Random rng, VisualizerControl owner)
        {
            double w = owner.ActualWidth;
            X = owner.GetNoteXPosition(Note, w);
            Width = owner.GetNoteWidth(Note, w);

            if (Held)
            {
                Height += 2.2 * dt;
                Y -= 2.2 * dt;

                if (_style == VisualStyle.Fire)
                {
                    for (int i = 0; i < 2; i++)
                        _particles.Add(new Particle(X + Width / 2.0, Y, HslToColor(rng.NextDouble() * 30, 1, 0.5), "fire", rng));
                }
                else if (_style == VisualStyle.Lightning)
                {
                    for (int i = 0; i < 2; i++)
                        _particles.Add(new Particle(X + Width / 2.0, Y, Colors.Cyan, "lightning", rng));
                }
            }
            else
            {
                Y -= 2.2 * dt;
                Age += dt;
            }

            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                _particles[i].Update(dt);
                if (_particles[i].Life <= 0) _particles.RemoveAt(i);
            }
        }

        public void Draw(DrawingContext dc, double hue, Color solidColor, Random rng)
        {
            Brush fill;
            if (_style == VisualStyle.Rainbow)
            {
                fill = new SolidColorBrush(HslToColor((Note - MinMidiNote) * 4.0, 0.8, 0.5));
            }
            else if (_style is VisualStyle.Solid or VisualStyle.SolidParticles)
            {
                fill = new SolidColorBrush(solidColor);
            }
            else if (_style is VisualStyle.Rgb or VisualStyle.RgbParticles)
            {
                fill = new SolidColorBrush(HslToColor(hue, 1.0, 0.5));
            }
            else if (_style == VisualStyle.Fire)
            {
                double flicker = rng.NextDouble() * 20.0;
                fill = new LinearGradientBrush(
                    HslToColor(20 + flicker, 1.0, 0.4),
                    HslToColor(55 + flicker, 1.0, 0.6),
                    90);
            }
            else
            {
                fill = new SolidColorBrush(Colors.Cyan);
            }

            dc.DrawRoundedRectangle(fill, null, new Rect(X, Y, Width, Height), 2, 2);

            foreach (var p in _particles)
            {
                p.Draw(dc, rng);
            }
        }

        private static Color GetBlockColor(VisualStyle style, Color solidColor, double hue, Random rng) => style switch
        {
            VisualStyle.Rgb or VisualStyle.RgbParticles => HslToColor(hue, 1.0, 0.5),
            VisualStyle.Solid or VisualStyle.SolidParticles => solidColor,
            VisualStyle.Rainbow => HslToColor(rng.NextDouble() * 360, 0.8, 0.5),
            VisualStyle.Fire => HslToColor(rng.NextDouble() * 30, 1.0, 0.5),
            VisualStyle.Lightning => Colors.Cyan,
            _ => Colors.White
        };
    }
}
