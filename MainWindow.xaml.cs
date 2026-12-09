using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NAudio.Midi;

namespace MidiVisualizer;

public partial class MainWindow : Window
{
    private MidiIn? _midiIn;
    private readonly SoundEngine _soundEngine;

    public MainWindow()
    {
        InitializeComponent();
        _soundEngine = new SoundEngine();
        Visualizer.SoundEngine = _soundEngine;
        SoundFontLabel.Text = _soundEngine.ActiveSoundFontName;
        LoadMidiDevices();
        Closed += (_, _) =>
        {
            DisposeMidi();
            _soundEngine.Dispose();
        };
    }

    private void LoadMidiDevices()
    {
        DisposeMidi();
        MidiDeviceCombo.Items.Clear();

        int count = MidiIn.NumberOfDevices;
        if (count == 0)
        {
            MidiDeviceCombo.Items.Add(new ComboBoxItem { Content = "No MIDI devices", Tag = -1 });
            MidiDeviceCombo.SelectedIndex = 0;
            UpdateMidiStatus(false, "No MIDI Device");
            return;
        }

        for (int i = 0; i < count; i++)
        {
            var info = MidiIn.DeviceInfo(i);
            MidiDeviceCombo.Items.Add(new ComboBoxItem { Content = info.ProductName, Tag = i });
        }

        MidiDeviceCombo.SelectedIndex = 0;
    }

    private void ConnectMidiDevice(int deviceIndex)
    {
        DisposeMidi();
        if (deviceIndex < 0)
        {
            UpdateMidiStatus(false, "No MIDI Device");
            return;
        }

        try
        {
            _midiIn = new MidiIn(deviceIndex);
            _midiIn.MessageReceived += OnMidiMessageReceived;
            _midiIn.ErrorReceived += (_, e) =>
            {
                Dispatcher.Invoke(() => UpdateMidiStatus(false, $"MIDI Error: {e.MidiEvent}"));
            };
            _midiIn.Start();
            UpdateMidiStatus(true, MidiIn.DeviceInfo(deviceIndex).ProductName);
        }
        catch (NAudio.MmException mmEx) when (mmEx.Result == NAudio.MmResult.MemoryAllocationError)
        {
            UpdateMidiStatus(false, "MIDI device in use by another app (close browser/DAW & click ↻)");
        }
        catch (Exception ex)
        {
            UpdateMidiStatus(false, $"Failed: {ex.Message}");
        }
    }

    private void OnMidiMessageReceived(object? sender, MidiInMessageEventArgs e)
    {
        if (e.MidiEvent is NoteOnEvent noteOn)
        {
            if (noteOn.Velocity > 0)
            {
                _soundEngine.NoteOn(noteOn.NoteNumber, noteOn.Velocity);
                Dispatcher.BeginInvoke(() => Visualizer.NoteOn(noteOn.NoteNumber, noteOn.Velocity, playAudio: false));
            }
            else
            {
                _soundEngine.NoteOff(noteOn.NoteNumber);
                Dispatcher.BeginInvoke(() => Visualizer.NoteOff(noteOn.NoteNumber, playAudio: false));
            }
        }
        else if (e.MidiEvent is NoteEvent noteOff && noteOff.CommandCode == MidiCommandCode.NoteOff)
        {
            _soundEngine.NoteOff(noteOff.NoteNumber);
            Dispatcher.BeginInvoke(() => Visualizer.NoteOff(noteOff.NoteNumber, playAudio: false));
        }
    }

    private void UpdateMidiStatus(bool connected, string text)
    {
        MidiStatusDot.Fill = new SolidColorBrush(connected
            ? Color.FromRgb(0x4C, 0xD9, 0x64)
            : Color.FromRgb(0xE0, 0x5A, 0x5A));
        MidiStatusText.Text = text;
    }

    private void DisposeMidi()
    {
        if (_midiIn is null) return;
        try
        {
            _midiIn.Stop();
            _midiIn.Dispose();
        }
        catch
        {
            // Ignore cleanup errors on device disconnect
        }
        _midiIn = null;
    }

    private void MidiDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MidiDeviceCombo.SelectedItem is ComboBoxItem item && item.Tag is int index)
            ConnectMidiDevice(index);
    }

    private void RefreshMidi_Click(object sender, RoutedEventArgs e) => LoadMidiDevices();

    private void StyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || StyleCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<VisualStyle>(item.Tag?.ToString(), out var style))
        {
            Visualizer.VisualStyle = style;
            ColorPanel.Visibility = style is VisualStyle.Solid or VisualStyle.SolidParticles
                ? Visibility.Visible
                : Visibility.Collapsed;
            RgbSpeedPanel.Visibility = style is VisualStyle.Rgb or VisualStyle.RgbParticles
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void ColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || ColorCombo.SelectedItem is not ComboBoxItem item) return;
        if (item.Tag is string hex && ColorConverter.ConvertFromString(hex) is Color color)
            Visualizer.SolidColor = color;
    }

    private void RgbSpeedCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || RgbSpeedCombo.SelectedItem is not ComboBoxItem item) return;
        if (double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
            Visualizer.RgbSpeed = speed;
    }

    private void KeyStyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Visualizer is null || KeyStyleCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<KeyStyle>(item.Tag?.ToString(), out var keyStyle))
            Visualizer.KeyStyle = keyStyle;
    }

    private void ShowKeysCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (Visualizer is not null)
            Visualizer.ShowKeys = ShowKeysCheck.IsChecked == true;
    }

    private void TransparentCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (Visualizer is null || RootBorder is null) return;
        bool transparent = TransparentCheck.IsChecked == true;
        Visualizer.IsTransparent = transparent;
        RootBorder.Background = transparent
            ? Brushes.Transparent
            : (Brush)FindResource("BgDarkBrush");
    }

    private void SoundCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_soundEngine is not null)
            _soundEngine.IsEnabled = SoundCheck.IsChecked == true;
    }

    private void LoadSf2_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select a SoundFont (.sf2) File",
            Filter = "SoundFont Files (*.sf2)|*.sf2|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                _soundEngine.LoadSoundFont(dialog.FileName);
                SoundFontLabel.Text = _soundEngine.ActiveSoundFontName;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not load SoundFont:\n{ex.Message}", "SoundFont Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            Maximize_Click(sender, e);
        else
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
