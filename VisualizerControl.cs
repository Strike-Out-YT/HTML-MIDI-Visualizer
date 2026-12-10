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
    private const double WhiteKeyHeight = 46;
    private const double FallSpeedPxPerMs = 0.22; // Speed for downward tutorial notes

    private int _minMidiNote = 21; // A0 (88-key default)
    private int _maxMidiNote = 108; // C8
    private int _whiteKeyCount = 52;

    private readonly List<NoteBlock> _activeNotes = new();
    private readonly List<Particle> _globalParticles = new();
    private readonly Dictionary<int, NoteBlock> _mouseHeldNotes = new();
    private readonly HashSet<int> _playbackHeldNotes = new();
    private readonly Random _rng = new();

    private List<PlaybackNote> _playbackNotes = new();
    private double _playbackTimeMs;
    private bool _isPlaybackMode;
    private bool _isPlayingBack;

    private double _hue;
    private DateTime _lastFrame = DateTime.UtcNow;

    public VisualStyle VisualStyle { get; set; } = VisualStyle.Rainbow;
    public Color SolidColor { get; set; } = Colors.Red;
    public double RgbSpeed { get; set; } = 1.0;
    public KeyStyle KeyStyle { get; set; } = KeyStyle.Original;
    public bool ShowKeys { get; set; } = true;
    public bool IsTransparent { get; set; }
    public SoundEngine? SoundEngine { get; set; }
    public bool IsPlayingBack => _isPlayingBack;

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

    public void SetKeyRange(int keyCount)
    {
        (_minMidiNote, _maxMidiNote) = keyCount switch
        {
            76 => (28, 103), // E1 to G7
            61 => (36, 96),  // C2 to C7
            49 => (36, 84),  // C2 to C6
            25 => (48, 72),  // C3 to C5
            _ => (21, 108)   // A0 to C8 (88 keys)
        };

        int whites = 0;
        for (int n = _minMidiNote; n <= _maxMidiNote; n++)
        {
            if (!IsBlackKey(n)) whites++;
        }
        _whiteKeyCount = Math.Max(1, whites);
        InvalidateVisual();
    }

    public void LoadPlaybackNotes(List<PlaybackNote> notes)
    {
        StopPlayback();
        _playbackNotes = notes;
        _playbackTimeMs = -2000; // 2-second lead-in before the first notes hit the keys
        _isPlaybackMode = true;
        _isPlayingBack = true;
    }

    public void PausePlayback()
    {
        _isPlayingBack = false;
        _playbackHeldNotes.Clear();
        SoundEngine?.AllNotesOff();
    }

    public void ResumePlayback()
    {
        if (_isPlaybackMode)
            _isPlayingBack = true;
    }

    public void StopPlayback()
    {
        _isPlaybackMode = false;
        _isPlayingBack = false;
        _playbackNotes.Clear();
        _playbackHeldNotes.Clear();
        _globalParticles.Clear();
        SoundEngine?.AllNotesOff();
        InvalidateVisual();
    }

    public void NoteOn(int midiNote, int velocity, bool playAudio = true)
    {
        if (midiNote < _minMidiNote || midiNote > _maxMidiNote) return;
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
        double elapsedSeconds = Math.Clamp((now - _lastFrame).TotalSeconds, 0.001, 0.05);
        double dt = elapsedSeconds * 60.0;
        _lastFrame = now;

        if (VisualStyle is VisualStyle.Rgb or VisualStyle.RgbParticles)
        {
            _hue = (_hue + RgbSpeed * dt) % 360.0;
        }

        // Update live rising note bars
        for (int i = _activeNotes.Count - 1; i >= 0; i--)
        {
            var block = _activeNotes[i];
            block.Update(dt, _rng, this);
            if (block.Y + block.Height < 0 || block.Age > 240)
            {
                _activeNotes.RemoveAt(i);
            }
        }

        // Update downward-falling MIDI tutorial playback
        if (_isPlaybackMode && _isPlayingBack)
        {
            _playbackTimeMs += elapsedSeconds * 1000.0;
            UpdatePlaybackState(dt);
        }

        for (int i = _globalParticles.Count - 1; i >= 0; i--)
        {
            _globalParticles[i].Update(dt);
            if (_globalParticles[i].Life <= 0) _globalParticles.RemoveAt(i);
        }

        InvalidateVisual();
    }

    private void UpdatePlaybackState(double dt)
    {
        double keyboardTop = ActualHeight - WhiteKeyHeight;
        double w = ActualWidth;

        foreach (var note in _playbackNotes)
        {
            if (note.NoteNumber < _minMidiNote || note.NoteNumber > _maxMidiNote) continue;

            // Trigger Note-On when the falling bar reaches the keyboard
            if (!note.AudioTriggered && _playbackTimeMs >= note.StartTimeMs)
            {
                note.AudioTriggered = true;
                _playbackHeldNotes.Add(note.NoteNumber);
                SoundEngine?.NoteOn(note.NoteNumber, note.Velocity);

                if (!note.SpawnedHitParticles && VisualStyle is VisualStyle.SolidParticles or VisualStyle.RgbParticles or VisualStyle.Fire or VisualStyle.Lightning)
                {
                    note.SpawnedHitParticles = true;
                    double x = GetNoteXPosition(note.NoteNumber, w) + GetNoteWidth(note.NoteNumber, w) / 2.0;
                    string pType = VisualStyle == VisualStyle.Fire ? "fire" : VisualStyle == VisualStyle.Lightning ? "lightning" : "burst";
                    Color pCol = GetStyleColor(note.NoteNumber, VisualStyle, SolidColor, _hue, _minMidiNote, _rng);
                    for (int i = 0; i < 8; i++)
                        _globalParticles.Add(new Particle(x, keyboardTop, pCol, pType, _rng));
                }
            }

            // Continuous fire/lightning particles while held during playback
            if (note.AudioTriggered && !note.AudioStopped && VisualStyle is VisualStyle.Fire or VisualStyle.Lightning)
            {
                double x = GetNoteXPosition(note.NoteNumber, w) + GetNoteWidth(note.NoteNumber, w) / 2.0;
                if (VisualStyle == VisualStyle.Fire)
                    _globalParticles.Add(new Particle(x, keyboardTop, HslToColor(_rng.NextDouble() * 30, 1, 0.5), "fire", _rng));
                else
                    _globalParticles.Add(new Particle(x, keyboardTop, Colors.Cyan, "lightning", _rng));
            }

            // Trigger Note-Off when the tail of the falling bar passes the keyboard
            if (!note.AudioStopped && _playbackTimeMs >= note.EndTimeMs)
            {
                note.AudioStopped = true;
                _playbackHeldNotes.Remove(note.NoteNumber);
                SoundEngine?.NoteOff(note.NoteNumber);
            }
        }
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
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        }

        // Draw live rising note bars
        foreach (var block in _activeNotes)
        {
            block.Draw(dc, _hue, SolidColor, _minMidiNote, _rng);
        }

        // Draw downward-falling tutorial notes
        if (_isPlaybackMode)
        {
            DrawFallingPlaybackNotes(dc, w, h);
        }

        foreach (var p in _globalParticles)
        {
            p.Draw(dc, _rng);
        }

        if (ShowKeys)
        {
            DrawPiano(dc, w, h);
        }
    }

    private void DrawFallingPlaybackNotes(DrawingContext dc, double width, double height)
    {
        double keyboardTop = ShowKeys ? height - WhiteKeyHeight : height;
        double lookAheadMs = (keyboardTop / FallSpeedPxPerMs) + 300;

        foreach (var note in _playbackNotes)
        {
            if (note.NoteNumber < _minMidiNote || note.NoteNumber > _maxMidiNote) continue;
            if (note.EndTimeMs < _playbackTimeMs) continue;
            if (note.StartTimeMs > _playbackTimeMs + lookAheadMs) break; // Sorted list optimization

            double timeUntilHit = note.StartTimeMs - _playbackTimeMs;
            double durationMs = note.EndTimeMs - note.StartTimeMs;

            double bottomY = keyboardTop - (timeUntilHit * FallSpeedPxPerMs);
            double barHeight = Math.Max(6, durationMs * FallSpeedPxPerMs);
            double topY = bottomY - barHeight;

            // Clamp bottom to keyboard top so the bar "drains" into the pressed key
            if (bottomY > keyboardTop)
            {
                barHeight = Math.Max(0, keyboardTop - topY);
                bottomY = keyboardTop;
            }

            if (barHeight <= 0 || bottomY < 0) continue;

            double x = GetNoteXPosition(note.NoteNumber, width);
            double noteW = GetNoteWidth(note.NoteNumber, width);
            Brush fill = GetStyleBrush(note.NoteNumber, VisualStyle, SolidColor, _hue, _minMidiNote, _rng);

            dc.DrawRoundedRectangle(fill, null, new Rect(x, topY, noteW, barHeight), 2, 2);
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
        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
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

        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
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
        if (_playbackHeldNotes.Contains(note)) return true;

        foreach (var b in _activeNotes)
        {
            if (b.Note == note && b.Held) return true;
        }
        return false;
    }

    internal double GetWhiteKeyWidth(double canvasWidth)
    {
        double baseW = canvasWidth / _whiteKeyCount;
        return KeyStyle == KeyStyle.ThinTapered ? baseW * 0.95 : baseW;
    }

    internal double GetBlackKeyWidth(double canvasWidth) => GetWhiteKeyWidth(canvasWidth) * 0.6;

    internal double GetKeyboardOffset(double canvasWidth)
    {
        if (KeyStyle == KeyStyle.ThinTapered)
            return (canvasWidth - GetWhiteKeyWidth(canvasWidth) * _whiteKeyCount) / 2.0;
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
        for (int i = _minMidiNote; i < midiNote; i++)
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

        if (pos.Y <= top + blackH)
        {
            double blackW = GetBlackKeyWidth(w);
            for (int note = _minMidiNote; note <= _maxMidiNote; note++)
            {
                if (!IsBlackKey(note)) continue;
                double x = GetNoteXPosition(note, w);
                if (pos.X >= x && pos.X <= x + blackW) return note;
            }
        }

        double whiteW = GetWhiteKeyWidth(w);
        double whiteX = GetKeyboardOffset(w);
        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
        {
            if (IsBlackKey(note)) continue;
            if (pos.X >= whiteX && pos.X <= whiteX + whiteW) return note;
            whiteX += whiteW;
        }

        return null;
    }

    internal static Brush GetStyleBrush(int note, VisualStyle style, Color solidColor, double hue, int minNote, Random rng)
    {
        if (style == VisualStyle.Rainbow)
            return new SolidColorBrush(HslToColor((note - minNote) * 4.0, 0.8, 0.5));
        if (style is VisualStyle.Solid or VisualStyle.SolidParticles)
            return new SolidColorBrush(solidColor);
        if (style is VisualStyle.Rgb or VisualStyle.RgbParticles)
            return new SolidColorBrush(HslToColor(hue, 1.0, 0.5));
        if (style == VisualStyle.Fire)
        {
            double flicker = rng.NextDouble() * 20.0;
            return new LinearGradientBrush(
                HslToColor(20 + flicker, 1.0, 0.4),
                HslToColor(55 + flicker, 1.0, 0.6),
                90);
        }
        return new SolidColorBrush(Colors.Cyan);
    }

    internal static Color GetStyleColor(int note, VisualStyle style, Color solidColor, double hue, int minNote, Random rng) => style switch
    {
        VisualStyle.Rgb or VisualStyle.RgbParticles => HslToColor(hue, 1.0, 0.5),
        VisualStyle.Solid or VisualStyle.SolidParticles => solidColor,
        VisualStyle.Rainbow => HslToColor((note - minNote) * 4.0, 0.8, 0.5),
        VisualStyle.Fire => HslToColor(rng.NextDouble() * 30, 1.0, 0.5),
        VisualStyle.Lightning => Colors.Cyan,
        _ => Colors.White
    };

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
                Color pColor = GetStyleColor(note, style, solidColor, hue, owner._minMidiNote, rng);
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

        public void Draw(DrawingContext dc, double hue, Color solidColor, int minNote, Random rng)
        {
            Brush fill = GetStyleBrush(Note, _style, solidColor, hue, minNote, rng);
            dc.DrawRoundedRectangle(fill, null, new Rect(X, Y, Width, Height), 2, 2);

            foreach (var p in _particles)
            {
                p.Draw(dc, rng);
            }
        }
    }
}

