using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Curse_Test
{
    public partial class Form1 : Form
    {
        private Dictionary<string, Button> noteNameToButton = new Dictionary<string, Button>();
        private Dictionary<(Keys key, bool isAlt, int octave), WaveOut> activePlayers = new Dictionary<(Keys key, bool isAlt, int octave), WaveOut>();
        private Dictionary<(Keys key, bool isAlt, int octave), InstrumentWaveProvider> activeProviders = new Dictionary<(Keys key, bool isAlt, int octave), InstrumentWaveProvider>();
        private Dictionary<Keys, (string noteName, float frequency)> keyMap = new Dictionary<Keys, (string noteName, float frequency)>();
        private Dictionary<Keys, (string noteName, float frequency)> blackKeyMap = new Dictionary<Keys, (string noteName, float frequency)>();
        private Dictionary<(Keys key, bool isAlt, int octave), NoteEvent> activeNoteEvents = new Dictionary<(Keys key, bool isAlt, int octave), NoteEvent>();
        private List<Button> serviceButtons = new List<Button>();

        private const int WM_MENUCHAR = 0x0120;
        private const int MNC_CLOSE = 0x1;

        private System.Windows.Forms.Timer cleanupTimer;
        private TimbreType currentTimbre = TimbreType.Organ;

        private List<NoteEvent> recordedMelody = new List<NoteEvent>();
        private Stopwatch recordStopwatch;
        private bool isRecording = false;
        private bool isPlayingBack = false;

        private bool isDarkMode = false;

        public Form1()
        {
            InitializeComponent();
            this.KeyPreview = true;
            this.KeyDown += Form1_KeyDown;
            this.KeyUp += Form1_KeyUp;

            if (Controls.Find("cmbTimbre", true).FirstOrDefault() is ComboBox cmb)
            {
                cmb.Items.AddRange(new string[] { "Пианино", "Орган", "Синтезатор", "Бас" });
                cmb.SelectedIndex = 1;
                cmb.SelectedIndexChanged += (s, e) =>
                {
                    currentTimbre = (TimbreType)cmb.SelectedIndex;
                };
            }

            SetupKeyMap();

            cleanupTimer = new System.Windows.Forms.Timer();
            cleanupTimer.Interval = 50;
            cleanupTimer.Tick += CleanupTimer_Tick;
            cleanupTimer.Start();

            WireButton("btnRecord", (s, e) => btnRecord_Click(s, e));
            WireButton("btnPlay", (s, e) => btnPlay_Click(s, e));
            WireButton("btnExport", (s, e) => btnExport_Click(s, e));
            WireButton("btnDarkMode", (s, e) => ToggleDarkMode());
            serviceButtons.Add(Controls.Find("btnRecord", true).FirstOrDefault() as Button);
            serviceButtons.Add(Controls.Find("btnPlay", true).FirstOrDefault() as Button);
            serviceButtons.Add(Controls.Find("btnExport", true).FirstOrDefault() as Button);
            serviceButtons.Add(Controls.Find("btnDarkMode", true).FirstOrDefault() as Button);
            serviceButtons.RemoveAll(b => b == null);

            UpdateButtonColors();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MENUCHAR)
            {
                m.Result = (IntPtr)((MNC_CLOSE << 16) | 0);
                return;
            }
            base.WndProc(ref m);
        }

        private void WireButton(string name, EventHandler handler)
        {
            var btn = Controls.Find(name, true).FirstOrDefault() as Button;
            if (btn != null)
                btn.Click += handler;
        }

        private void ToggleDarkMode()
        {
            isDarkMode = !isDarkMode;

            if (isDarkMode)
            {
                this.BackColor = Color.FromArgb(30, 30, 30);
                this.ForeColor = Color.White;
                if (Controls.Find("btnDarkMode", true).FirstOrDefault() is Button b)
                    b.Text = "Светлая тема";
            }
            else
            {
                this.BackColor = SystemColors.Control;
                this.ForeColor = SystemColors.ControlText;
                if (Controls.Find("btnDarkMode", true).FirstOrDefault() is Button b)
                    b.Text = "Тёмная тема";
            }

            UpdateButtonColors();
        }

        private void UpdateButtonColors()
        {
            foreach (var btn in noteNameToButton.Values)
            {
                string noteName = (string)btn.Tag;
                bool isBlack = noteName.Contains("#");

                if (isDarkMode)
                {
                    btn.BackColor = isBlack ? Color.FromArgb(40, 40, 40) : Color.FromArgb(60, 60, 60);
                    btn.ForeColor = Color.White;
                    btn.FlatAppearance.BorderColor = Color.Gray;
                }
                else
                {
                    btn.BackColor = isBlack ? Color.Black : SystemColors.Control;
                    btn.ForeColor = isBlack ? Color.White : SystemColors.ControlText;
                    btn.FlatAppearance.BorderColor = SystemColors.ControlDark;
                }

                int borderWidth = btn.FlatAppearance.BorderSize;
                btn.FlatAppearance.BorderSize = 0;
                btn.FlatAppearance.BorderSize = borderWidth;
            }

            foreach (var btn in serviceButtons)
            {
                if (btn != null)
                {
                    if (isDarkMode)
                    {
                        btn.BackColor = Color.FromArgb(50, 50, 50);
                        btn.ForeColor = Color.White;
                        btn.FlatAppearance.BorderColor = Color.Gray;
                    }
                    else
                    {
                        btn.BackColor = SystemColors.Control;
                        btn.ForeColor = SystemColors.ControlText;
                        btn.FlatAppearance.BorderColor = SystemColors.ControlDark;
                    }

                    int borderWidth = btn.FlatAppearance.BorderSize;
                    btn.FlatAppearance.BorderSize = 0;
                    btn.FlatAppearance.BorderSize = borderWidth;
                }
            }
        }

        private void btnRecord_Click(object sender, EventArgs e)
        {
            if (!isRecording)
            {
                recordedMelody.Clear();
                activeNoteEvents.Clear();
                recordStopwatch = Stopwatch.StartNew();
                isRecording = true;
                ((Button)sender).Text = "Остановить запись";
            }
            else
            {
                recordStopwatch.Stop();
                isRecording = false;
                ((Button)sender).Text = "Запись";

                long now = recordStopwatch.ElapsedMilliseconds;
                foreach (var ev in activeNoteEvents.Values)
                {
                    if (ev.DurationMs == -1)
                        ev.DurationMs = now - ev.StartTimeMs;
                }
                activeNoteEvents.Clear();
            }
        }

        private void btnPlay_Click(object sender, EventArgs e)
        {
            if (recordedMelody.Count == 0) return;
            if (isPlayingBack) return;

            isPlayingBack = true;
            Task.Run(() => PlayRecordedMelody());
        }

        private void btnExport_Click(object sender, EventArgs e)
        {
            if (recordedMelody.Count == 0)
            {
                MessageBox.Show("Нет записанной мелодии.");
                return;
            }

            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "WAV файлы|*.wav";
                sfd.FileName = "melody.wav";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        ExportToWav(sfd.FileName);
                        MessageBox.Show($"Мелодия сохранена: {sfd.FileName}");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка при экспорте: {ex.Message}");
                    }
                }
            }
        }

        private void PlayRecordedMelody()
        {
            if (recordedMelody.Count == 0) return;

            var sorted = recordedMelody.OrderBy(ev => ev.StartTimeMs).ToList();
            long totalDuration = sorted.Max(ev => ev.StartTimeMs + ev.DurationMs);

            Stopwatch playbackTimer = Stopwatch.StartNew();
            int nextIndex = 0;

            var activeNotes = new Dictionary<NoteEvent, (WaveOut output, InstrumentWaveProvider provider)>();

            while (playbackTimer.ElapsedMilliseconds < totalDuration && isPlayingBack)
            {
                long now = playbackTimer.ElapsedMilliseconds;

                while (nextIndex < sorted.Count && sorted[nextIndex].StartTimeMs <= now)
                {
                    var ev = sorted[nextIndex];
                    var provider = new InstrumentWaveProvider
                    {
                        Frequency = ev.Frequency,
                        Timbre = ev.Timbre
                    };
                    var output = new WaveOut();
                    output.Init(provider);
                    output.Play();
                    activeNotes[ev] = (output, provider);
                    nextIndex++;
                }

                var toRemove = new List<NoteEvent>();
                foreach (var kvp in activeNotes)
                {
                    var ev = kvp.Key;
                    long endTime = ev.StartTimeMs + ev.DurationMs;
                    if (now >= endTime)
                    {
                        kvp.Value.provider.StartRelease();
                    }

                    if (kvp.Value.provider.IsFullyReleased)
                    {
                        toRemove.Add(ev);
                    }
                }

                foreach (var ev in toRemove)
                {
                    var (output, _) = activeNotes[ev];
                    try
                    {
                        output.Stop();
                        output.Dispose();
                    }
                    catch { }
                    activeNotes.Remove(ev);
                }

                Thread.Sleep(10);
            }

            foreach (var (output, provider) in activeNotes.Values)
            {
                provider.StartRelease();
                int waitMs = 0;
                while (!provider.IsFullyReleased && waitMs < 1200)
                {
                    Thread.Sleep(10);
                    waitMs += 10;
                }
                try { output.Stop(); output.Dispose(); } catch { }
            }

            isPlayingBack = false;
        }

        private void ExportToWav(string filePath)
        {
            if (recordedMelody.Count == 0) return;

            var melody = recordedMelody.OrderBy(ev => ev.StartTimeMs).ToList();
            long totalDurationMs = melody.Max(ev => ev.StartTimeMs + ev.DurationMs);
            int sampleRate = 44100;
            int totalSamples = (int)(totalDurationMs * sampleRate / 1000.0) + sampleRate;

            float[] fullBuffer = new float[totalSamples];

            foreach (var ev in melody)
            {
                int startSample = (int)(ev.StartTimeMs * sampleRate / 1000.0);
                int durationSamples = (int)(ev.DurationMs * sampleRate / 1000.0);
                if (durationSamples <= 0) durationSamples = 100;

                float[] noteBuffer = GenerateNoteBuffer(ev.Frequency, ev.Timbre, durationSamples, sampleRate);

                int endSample = Math.Min(startSample + noteBuffer.Length, totalSamples);
                for (int i = 0; i < noteBuffer.Length && (startSample + i) < totalSamples; i++)
                {
                    fullBuffer[startSample + i] += noteBuffer[i];
                }
            }

            float max = 0;
            foreach (float sample in fullBuffer)
                if (Math.Abs(sample) > max) max = Math.Abs(sample);
            if (max > 0.001f)
            {
                for (int i = 0; i < fullBuffer.Length; i++)
                    fullBuffer[i] = Math.Max(-1f, Math.Min(1f, fullBuffer[i] / max));
            }

            using (var writer = new WaveFileWriter(filePath, new WaveFormat(sampleRate, 16, 1)))
            {
                foreach (float sample in fullBuffer)
                {
                    writer.WriteSample(sample);
                }
            }
        }

        private float[] GenerateNoteBuffer(float frequency, TimbreType timbre, int durationSamples, int sampleRate)
        {
            float[] buffer = new float[durationSamples];
            double phase = 0.0;
            int played = 0;

            GetEnvelope(timbre, out int attack, out int decay, out double sustain);
            int releaseSamples = sampleRate; 

            for (int i = 0; i < durationSamples; i++)
            {
                double raw = 0;
                switch (timbre)
                {
                    case TimbreType.Synth:
                        raw = 1.0 - 2.0 * phase;
                        break;
                    case TimbreType.Bass:
                        raw = Math.Sin(2 * Math.PI * phase) * 0.9 + Math.Sin(2 * Math.PI * phase * 0.5) * 0.3;
                        break;
                    default:
                        raw = Math.Sin(2 * Math.PI * phase);
                        break;
                }

                double env = 1.0;
                if (played < attack)
                    env = (double)played / attack;
                else if (played < attack + decay)
                    env = 1.0 - (1.0 - sustain) * (double)(played - attack) / decay;
                else
                    env = sustain;

                if (i >= durationSamples - releaseSamples)
                {
                    int relProg = i - (durationSamples - releaseSamples);
                    env *= (double)(releaseSamples - relProg) / releaseSamples;
                }

                buffer[i] = (float)(raw * 0.3 * env);
                phase += frequency / sampleRate;
                if (phase >= 1.0) phase -= 1.0;
                played++;
            }

            return buffer;
        }

        private void GetEnvelope(TimbreType timbre, out int attack, out int decay, out double sustain)
        {
            int sr = 44100;
            switch (timbre)
            {
                case TimbreType.Piano:
                    attack = (int)(0.001 * sr);
                    decay = (int)(0.6 * sr);
                    sustain = 0.0;
                    break;
                case TimbreType.Organ:
                    attack = (int)(0.1 * sr);
                    decay = 0;
                    sustain = 1.0;
                    break;
                case TimbreType.Synth:
                    attack = (int)(0.01 * sr);
                    decay = (int)(0.1 * sr);
                    sustain = 0.8;
                    break;
                case TimbreType.Bass:
                default:
                    attack = (int)(0.05 * sr);
                    decay = (int)(0.3 * sr);
                    sustain = 0.6;
                    break;
            }
        }


        private void CleanupTimer_Tick(object sender, EventArgs e)
        {
            var toRemove = new List<(Keys key, bool isAlt, int octave)>();
            foreach (var kvp in activeProviders)
            {
                if (kvp.Value.IsFullyReleased)
                {
                    toRemove.Add(kvp.Key);
                }
            }

            foreach (var key in toRemove)
            {
                if (activePlayers.TryGetValue(key, out WaveOut player))
                {
                    player.Stop();
                    player.Dispose();
                    activePlayers.Remove(key);
                }
                activeProviders.Remove(key);
            }
        }

        private void SetupKeyMap()
        {
            var allNotes = new (string noteName, Keys keyCode, bool isBlack)[]
            {
                ("C3",  Keys.A, false),
                ("C#3", Keys.A, true),
                ("D3",  Keys.S, false),
                ("D#3", Keys.S, true),
                ("E3",  Keys.D, false),
                ("F3",  Keys.F, false),
                ("F#3", Keys.F, true),
                ("G3",  Keys.G, false),
                ("G#3", Keys.G, true),
                ("A3",  Keys.H, false),
                ("A#3", Keys.H, true),
                ("B3",  Keys.J, false),
                ("C4",  Keys.K, false),
                ("C#4", Keys.K, true),
                ("D4",  Keys.L, false),
                ("D#4", Keys.L, true),
                ("E4",  Keys.OemSemicolon, false),
                ("F4",  Keys.OemQuotes, false),
                ("F#4", Keys.OemQuotes, true),
                ("G4",  Keys.O, false),
                ("G#4", Keys.O, true),
                ("A4",  Keys.P, false),
                ("A#4", Keys.P, true),
                ("B4",  Keys.OemOpenBrackets, false),
                ("C5",  Keys.OemCloseBrackets, false)
            };

            var frequencies = new float[]
            {
                130.81f, 138.59f, 146.83f, 155.56f, 164.81f, 174.61f, 185.00f, 196.00f, 207.65f, 220.00f,
                233.08f, 246.94f, 261.63f, 277.18f, 293.66f, 311.13f, 329.63f, 349.23f, 369.99f, 392.00f,
                415.30f, 440.00f, 466.16f, 493.88f, 523.25f
            };

            keyMap = new Dictionary<Keys, (string, float)>();
            blackKeyMap = new Dictionary<Keys, (string, float)>();

            for (int i = 0; i < allNotes.Length; i++)
            {
                var (noteName, keyCode, isBlack) = allNotes[i];
                float freq = frequencies[i];

                if (isBlack)
                {
                    blackKeyMap[keyCode] = (noteName, freq);
                }
                else
                {
                    keyMap[keyCode] = (noteName, freq);
                }
            }

            noteNameToButton = new Dictionary<string, Button>();
            foreach (var (noteName, _, _) in allNotes)
            {
                string btnName = "btn" + noteName.Replace("#", "s");
                Button btn = this.Controls.Find(btnName, true).FirstOrDefault() as Button;
                if (btn != null)
                {
                    noteNameToButton[noteName] = btn;
                    btn.Tag = noteName;
                    btn.FlatAppearance.BorderSize = 1;
                    btn.MouseDown += KeyButton_MouseDown;
                    btn.MouseUp += KeyButton_MouseUp;
                }
            }

            UpdateButtonColors();
        }

        public enum TimbreType
        {
            Piano,
            Organ,
            Synth,
            Bass
        }

        public class NoteEvent
        {
            public string NoteName;
            public float Frequency;
            public bool IsBlack;
            public int OctaveShift;
            public TimbreType Timbre;
            public long StartTimeMs;
            public long DurationMs;
        }

        public class InstrumentWaveProvider : WaveProvider16
        {
            public float Frequency { get; set; } = 440f;
            public double Phase { get; set; } = 0.0;
            public TimbreType Timbre { get; set; } = TimbreType.Organ;

            private readonly object lockObject = new object();
            private bool isPlaying = true;
            private int releaseRemainingSamples = 0;
            private int playedSamples = 0;

            private const int SampleRate = 44100;
            private int attackSamples;
            private int decaySamples;
            private double sustainLevel;
            private const int MinReleaseSamples = 44100; 

            public bool IsFullyReleased => releaseRemainingSamples <= 0 && !isPlaying;

            public InstrumentWaveProvider() : base(SampleRate, 1)
            {
                playedSamples = 0;
                UpdateEnvelope();
            }

            private void UpdateEnvelope()
            {
                switch (Timbre)
                {
                    case TimbreType.Piano:
                        attackSamples = (int)(0.001 * SampleRate);
                        decaySamples = (int)(0.6 * SampleRate);
                        sustainLevel = 0.0;
                        break;
                    case TimbreType.Organ:
                        attackSamples = (int)(0.1 * SampleRate);
                        decaySamples = 0;
                        sustainLevel = 1.0;
                        break;
                    case TimbreType.Synth:
                        attackSamples = (int)(0.01 * SampleRate);
                        decaySamples = (int)(0.1 * SampleRate);
                        sustainLevel = 0.8;
                        break;
                    case TimbreType.Bass:
                        attackSamples = (int)(0.05 * SampleRate);
                        decaySamples = (int)(0.3 * SampleRate);
                        sustainLevel = 0.6;
                        break;
                    default:
                        attackSamples = 0;
                        decaySamples = 0;
                        sustainLevel = 1.0;
                        break;
                }
            }

            public void StartRelease()
            {
                lock (lockObject)
                {
                    if (isPlaying)
                    {
                        isPlaying = false;
                        releaseRemainingSamples = MinReleaseSamples;
                    }
                }
            }

            public override int Read(short[] buffer, int offset, int count)
            {
                lock (lockObject)
                {
                    if (releaseRemainingSamples <= 0 && !isPlaying)
                    {
                        Array.Clear(buffer, offset, count);
                        return count;
                    }

                    double baseAmplitude = 0.3;
                    switch (Timbre)
                    {
                        case TimbreType.Piano: baseAmplitude = 0.4; break;
                        case TimbreType.Bass: baseAmplitude = 0.35; break;
                        case TimbreType.Synth: baseAmplitude = 0.25; break;
                    }

                    for (int i = 0; i < count; i++)
                    {
                        double rawSample = 0.0;

                        switch (Timbre)
                        {
                            case TimbreType.Synth:
                                rawSample = 1.0 - 2.0 * Phase;
                                break;
                            case TimbreType.Bass:
                                rawSample = Math.Sin(2 * Math.PI * Phase) * 0.9 +
                                           Math.Sin(2 * Math.PI * Phase * 0.5) * 0.3;
                                break;
                            default:
                                rawSample = Math.Sin(2 * Math.PI * Phase);
                                break;
                        }

                        double envelope = 1.0;

                        if (isPlaying)
                        {
                            if (playedSamples < attackSamples)
                                envelope = (double)playedSamples / attackSamples;
                            else if (playedSamples < attackSamples + decaySamples)
                            {
                                double progress = (double)(playedSamples - attackSamples) / decaySamples;
                                envelope = 1.0 - (1.0 - sustainLevel) * progress;
                            }
                            else
                                envelope = sustainLevel;

                            playedSamples++;
                        }
                        else if (releaseRemainingSamples > 0)
                        {
                            envelope = sustainLevel * ((double)releaseRemainingSamples / MinReleaseSamples);
                            releaseRemainingSamples--;
                        }
                        else
                        {
                            envelope = 0.0;
                        }

                        double sample = rawSample * short.MaxValue * baseAmplitude * envelope;
                        if (sample > short.MaxValue) sample = short.MaxValue;
                        if (sample < short.MinValue) sample = short.MinValue;

                        buffer[offset + i] = (short)sample;

                        Phase += Frequency / SampleRate;
                        if (Phase >= 1.0) Phase -= 1.0;
                    }

                    return count;
                }
            }
        }

        private void PlayNote(Keys keyCode, string noteName, bool isAlt, Keys modifiers)
        {
            int octaveShift = 0;
            if (modifiers.HasFlag(Keys.Control)) octaveShift = -1;
            else if (modifiers.HasFlag(Keys.Shift)) octaveShift = 1;

            var key = (keyCode, isAlt, octaveShift);
            if (activePlayers.ContainsKey(key)) return;

            float baseFreq = GetFrequencyByName(noteName);
            float freq = baseFreq * (float)Math.Pow(2, octaveShift);

            var provider = new InstrumentWaveProvider
            {
                Frequency = freq,
                Timbre = currentTimbre
            };

            var output = new WaveOut();
            output.Init(provider);
            output.Play();

            activePlayers[key] = output;
            activeProviders[key] = provider;

            if (noteNameToButton.TryGetValue(noteName, out Button btn))
            {
                Color pressedColor = isDarkMode ? Color.Gray : Color.LightGray;
                btn.BackColor = pressedColor;
                btn.FlatAppearance.BorderSize = 3;
                btn.Refresh();
            }

            if (isRecording && !isPlayingBack)
            {
                var noteEvent = new NoteEvent
                {
                    NoteName = noteName,
                    Frequency = freq,
                    IsBlack = isAlt,
                    OctaveShift = octaveShift,
                    Timbre = currentTimbre,
                    StartTimeMs = recordStopwatch.ElapsedMilliseconds,
                    DurationMs = -1
                };
                activeNoteEvents[key] = noteEvent;
                recordedMelody.Add(noteEvent);
            }
        }

        private void ReleaseNote(Keys keyCode, bool isAlt, Keys modifiers)
        {
            int octaveShift = 0;
            if (modifiers.HasFlag(Keys.Control)) octaveShift = -1;
            else if (modifiers.HasFlag(Keys.Shift)) octaveShift = 1;

            var key = (keyCode, isAlt, octaveShift);
            if (activeProviders.TryGetValue(key, out InstrumentWaveProvider provider))
            {
                provider.StartRelease();

                string noteName = GetNoteNameByKeyAndAlt(keyCode, isAlt);
                if (noteName != null && noteNameToButton.TryGetValue(noteName, out Button btn))
                {
                    bool isBlack = noteName.Contains("#");
                    if (isDarkMode)
                    {
                        btn.BackColor = isBlack ? Color.FromArgb(40, 40, 40) : Color.FromArgb(60, 60, 60);
                    }
                    else
                    {
                        btn.BackColor = isBlack ? Color.Black : SystemColors.Control;
                    }
                    btn.FlatAppearance.BorderSize = 1;
                    btn.Refresh();
                }

                if (isRecording && !isPlayingBack)
                {
                    if (activeNoteEvents.TryGetValue(key, out NoteEvent ev))
                    {
                        ev.DurationMs = recordStopwatch.ElapsedMilliseconds - ev.StartTimeMs;
                        activeNoteEvents.Remove(key);
                    }
                }
            }
        }

        private void Form1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Menu || e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey)
                return;

            bool isAlt = e.Modifiers.HasFlag(Keys.Alt);

            if (isAlt && blackKeyMap.TryGetValue(e.KeyCode, out var black))
            {
                PlayNote(e.KeyCode, black.noteName, true, e.Modifiers);
            }
            else if (keyMap.TryGetValue(e.KeyCode, out var white))
            {
                PlayNote(e.KeyCode, white.noteName, false, e.Modifiers);
            }
        }

        private void Form1_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Menu || e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey)
                return;

            bool isAlt = e.Modifiers.HasFlag(Keys.Alt);
            ReleaseNote(e.KeyCode, isAlt, e.Modifiers);
        }

        private void KeyButton_MouseDown(object sender, MouseEventArgs e)
        {
            var btn = (Button)sender;
            string noteName = (string)btn.Tag;
            bool isBlack = noteName.Contains("#");
            Keys keyCode = GetKeyCodeByNoteName(noteName);
            PlayNote(keyCode, noteName, isBlack, Keys.None);
        }

        private void KeyButton_MouseUp(object sender, MouseEventArgs e)
        {
            var btn = (Button)sender;
            string noteName = (string)btn.Tag;
            bool isBlack = noteName.Contains("#");
            Keys keyCode = GetKeyCodeByNoteName(noteName);
            ReleaseNote(keyCode, isBlack, Keys.None);
        }

        private string GetNoteNameByKeyAndAlt(Keys key, bool isAlt)
        {
            if (isAlt)
            {
                if (blackKeyMap.TryGetValue(key, out var v)) return v.noteName;
            }
            else
            {
                if (keyMap.TryGetValue(key, out var v)) return v.noteName;
            }
            return null;
        }

        private float GetFrequencyByName(string noteName)
        {
            var names = new[] { "C3", "C#3", "D3", "D#3", "E3", "F3", "F#3", "G3", "G#3", "A3", "A#3", "B3", "C4", "C#4", "D4", "D#4", "E4", "F4", "F#4", "G4", "G#4", "A4", "A#4", "B4", "C5" };
            var freqs = new float[] { 130.81f, 138.59f, 146.83f, 155.56f, 164.81f, 174.61f, 185.00f, 196.00f, 207.65f, 220.00f,
                233.08f, 246.94f, 261.63f, 277.18f, 293.66f, 311.13f, 329.63f, 349.23f, 369.99f, 392.00f,
                415.30f, 440.00f, 466.16f, 493.88f, 523.25f };
            for (int i = 0; i < names.Length; i++)
                if (names[i] == noteName) return freqs[i];
            return 440f;
        }

        private Keys GetKeyCodeByNoteName(string noteName)
        {
            foreach (var kvp in keyMap) if (kvp.Value.Item1 == noteName) return kvp.Key;
            foreach (var kvp in blackKeyMap) if (kvp.Value.Item1 == noteName) return kvp.Key;
            return Keys.None;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            isPlayingBack = false;
            cleanupTimer?.Stop();
            cleanupTimer?.Dispose();

            foreach (var provider in activeProviders.Values)
            {
                provider.StartRelease();
            }

            Thread.Sleep(1100);

            foreach (var player in activePlayers.Values)
            {
                try { player.Stop(); player.Dispose(); } catch { }
            }

            base.OnFormClosed(e);
        }
    }
}