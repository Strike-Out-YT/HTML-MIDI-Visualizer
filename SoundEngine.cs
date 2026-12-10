using System.IO;
using MeltySynth;
using NAudio.CoreAudioApi;
using NAudio.Midi;
using NAudio.Wave;

namespace MidiVisualizer;

public sealed class SoundEngine : IDisposable
{
    private const int SampleRate = 44100;

    private readonly object _lock = new();
    private Synthesizer? _synthesizer;
    private WasapiOut? _waveOut;
    private MidiOut? _fallbackMidiOut;

    public bool IsEnabled { get; set; } = true;
    public string ActiveSoundFontName { get; private set; } = "Windows GS Synth (Default)";

    public SoundEngine()
    {
        string defaultSf2 = Path.Combine(AppContext.BaseDirectory, "default.sf2");
        if (File.Exists(defaultSf2))
        {
            LoadSoundFont(defaultSf2);
        }
        else
        {
            InitFallbackMidiOut();
        }
    }

    private void InitFallbackMidiOut()
    {
        try
        {
            if (MidiOut.NumberOfDevices > 0)
            {
                _fallbackMidiOut = new MidiOut(0);
                ActiveSoundFontName = "Windows GS Synth (Default)";
            }
            else
            {
                ActiveSoundFontName = "No Audio Synth";
            }
        }
        catch
        {
            ActiveSoundFontName = "No Audio Synth";
        }
    }

    public void LoadSoundFont(string sf2Path)
    {
        var synth = new Synthesizer(sf2Path, SampleRate);
        var provider = new SynthSampleProvider(synth, _lock);
        var waveOut = new WasapiOut(AudioClientShareMode.Shared, true, 10);
        waveOut.Init(provider);
        waveOut.Play();

        lock (_lock)
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();
            _fallbackMidiOut?.Dispose();
            _fallbackMidiOut = null;

            _synthesizer = synth;
            _waveOut = waveOut;
            ActiveSoundFontName = Path.GetFileName(sf2Path);
        }
    }

    public void NoteOn(int note, int velocity)
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            if (_synthesizer is not null)
            {
                _synthesizer.NoteOn(0, note, velocity);
            }
            else
            {
                _fallbackMidiOut?.Send(MidiMessage.StartNote(note, velocity, 1).RawData);
            }
        }
    }

    public void NoteOff(int note)
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            if (_synthesizer is not null)
            {
                _synthesizer.NoteOff(0, note);
            }
            else
            {
                _fallbackMidiOut?.Send(MidiMessage.StopNote(note, 0, 1).RawData);
            }
        }
    }
    
    public void AllNotesOff()
    {
        lock (_lock)
        {
            _synthesizer?.NoteOffAll(false);
            if (_fallbackMidiOut is not null)
            {
                for (int note = 0; note < 128; note++)
                {
                    _fallbackMidiOut.Send(MidiMessage.StopNote(note, 0, 1).RawData);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();
            _waveOut = null;
            _synthesizer = null;
            _fallbackMidiOut?.Dispose();
            _fallbackMidiOut = null;
        }
    }

    private sealed class SynthSampleProvider : ISampleProvider
    {
        private readonly Synthesizer _synth;
        private readonly object _lock;
        private float[] _left = Array.Empty<float>();
        private float[] _right = Array.Empty<float>();

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

        public SynthSampleProvider(Synthesizer synth, object syncLock)
        {
            _synth = synth;
            _lock = syncLock;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = count / 2;
            if (_left.Length < frames)
            {
                _left = new float[frames];
                _right = new float[frames];
            }

            lock (_lock)
            {
                _synth.Render(_left.AsSpan(0, frames), _right.AsSpan(0, frames));
            }

            for (int i = 0; i < frames; i++)
            {
                buffer[offset + i * 2] = _left[i];
                buffer[offset + i * 2 + 1] = _right[i];
            }

            return frames * 2;
        }
    }
}
