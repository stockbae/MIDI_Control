using NAudio.Midi;
using System.Collections.Concurrent;

namespace splitKBmicrotone
{
    public partial class Form1 : Form
    {
        private MidiIn? midiIn;
        private MidiOut? midiOut;

        //mpe config
        private const int FirstVoiceChannel = 2;
        private const int LastVoiceChannel = 16;

        private const int PitchBendRangeSemitones = 48;//manually set on oxi coral

        private const int PitchBendCenter = 8192;

        //voice management
        private readonly Queue<int> freeChannels = new();
        private readonly ConcurrentDictionary<int, int> noteToChannel = new();
        private readonly object channelLock = new();

        //per-channel bend tracking for glide continuity
        private readonly ConcurrentDictionary<int, int> channelCurrentBend = new();

        //volatile tuning function. takes midi note, returns pitch offset in cents
        private volatile Func<int, double> getCentsForNote = _ => 0.0;
        //state of c6 key to use as modifier key
        private volatile bool c6Held = false;

        //c6 sustain hold: notes held while c6 is down, released when c6 is released
        private readonly List<(int channel, int noteNumber)> sustainedNotes = new();
        private readonly object sustainLock = new();

        //b5 bend modifier: mute new notes while held, bend existing notes to them on release
        private volatile bool b5Held = false;
        private readonly List<int> b5TargetNotes = new();
        private readonly List<(int channel, int noteNumber)> b5ActiveNotes = new();
        private readonly object b5Lock = new();

        //glide settings
        private const int GlideIntervalMs = 10;//timer tick interval
        private const int GlideDurationMs = 500;//total glide time in ms
        private readonly List<System.Threading.Timer> glideTimers = new();
        private readonly object glideLock = new();

        public Form1()
        {
            InitializeComponent();
            InitializeMidi();

            rbPassthrough.CheckedChanged += (_, _) => UpdateTuningMode();
            rbQuarterToneUp.CheckedChanged += (_, _) => UpdateTuningMode();
            rbC6Modifier24tet.CheckedChanged += (_, _) => UpdateTuningMode();
            rbJustIntonationC.CheckedChanged += (_, _) => UpdateTuningMode();
            rbC6Sustain.CheckedChanged += (_, _) => UpdateTuningMode();
        }

        private void UpdateTuningMode()
        {
            if (rbPassthrough.Checked)
                getCentsForNote = Tuning_Passthrough;
            else if (rbQuarterToneUp.Checked)
                getCentsForNote = Tuning_QuarterToneUp;
            else if (rbC6Modifier24tet.Checked)
                getCentsForNote = Tuning_c6Modifier24tet;
            else if (rbJustIntonationC.Checked)
                getCentsForNote = Tuning_JustIntonationC;
            else if (rbC6Sustain.Checked)
                getCentsForNote = Tuning_Passthrough;
        }

        //METHODS FOR TUNING OPTIONS------------------------
        //
        private static double Tuning_Passthrough(int midiNote) => 0.0;//passthrough all midi unaltered

        private static double Tuning_QuarterToneUp(int midiNote) => 50.0;//everything tuned up a quartertone
        
        private double Tuning_c6Modifier24tet(int midiNote) => c6Held ? 50.0 : 0.0;//c6 is modifier key, while pressed, any other not played is tuned up a quartertone

        private double Tuning_JustIntonationC(int midiNote) //just intonation based on root C
        { 
            double[] justOffsets = { 0, -11.73, 3.91, -15.64, -13.69, -1.96, -9.78, 1.96, -13.69, -15.64, -17.6, -11.73 };
            int degree = midiNote % 12;
            return justOffsets[degree];
        }
        

        private void InitializeMidi()
        {
            for (int i = 0; i < MidiIn.NumberOfDevices; i++)
                cmbMidiIn.Items.Add(MidiIn.DeviceInfo(i).ProductName);

            for (int i = 0; i < MidiOut.NumberOfDevices; i++)
                cmbMidiOut.Items.Add(MidiOut.DeviceInfo(i).ProductName);

            // Default to MIDISPORT Uno if available, otherwise first device
            int defaultIn = cmbMidiIn.Items.IndexOf("MIDISPORT Uno In");
            cmbMidiIn.SelectedIndex = defaultIn >= 0 ? defaultIn : (cmbMidiIn.Items.Count > 0 ? 0 : -1);

            int defaultOut = cmbMidiOut.Items.IndexOf("MIDISPORT Uno Out");
            cmbMidiOut.SelectedIndex = defaultOut >= 0 ? defaultOut : (cmbMidiOut.Items.Count > 0 ? 0 : -1);
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (midiIn != null)
            {
                StopMidi();
                btnStart.Text = "Start";
                return;
            }

            midiIn = new MidiIn(cmbMidiIn.SelectedIndex);
            midiOut = new MidiOut(cmbMidiOut.SelectedIndex);

            lock (channelLock)
            {
                freeChannels.Clear();
                for (int ch = FirstVoiceChannel; ch <= LastVoiceChannel; ch++)
                    freeChannels.Enqueue(ch);
            }

            channelCurrentBend.Clear();

            UpdateTuningMode();

            midiIn.MessageReceived += MidiIn_MessageReceived;
            midiIn.Start();

            btnStart.Text = "Stop";
        }

        private void MidiIn_MessageReceived(object? sender, MidiInMessageEventArgs e)
        {
            if (midiOut == null) return;

            var midiEvent = e.MidiEvent;

            switch (midiEvent)
            {
                case NoteOnEvent noteOn when noteOn.Velocity > 0:
                    ProcessNoteOn(noteOn);
                    break;

                case NoteOnEvent noteOn when noteOn.Velocity == 0:
                    ProcessNoteOff(noteOn);
                    break;

                case NoteEvent noteOff when noteOff.CommandCode == MidiCommandCode.NoteOff:
                    ProcessNoteOff(noteOff);
                    break;

                case ChannelAfterTouchEvent:
                case ControlChangeEvent:
                    midiOut.Send(e.RawMessage);
                    break;

                default:
                    // Block keyboard pitch bend
                    break;
            }
        }

        private void ProcessNoteOn(NoteOnEvent noteOn)
        {
            if (midiOut == null) return;

            //handle b5 modifier key (note 83) in C6 Sustain mode
            if (noteOn.NoteNumber == 83 && rbC6Sustain.Checked)
            {
                b5Held = true;
                // snapshot currently sustained notes for bend targeting
                lock (b5Lock)
                {
                    b5TargetNotes.Clear();
                    b5ActiveNotes.Clear();

                    lock (sustainLock)
                    {
                        b5ActiveNotes.AddRange(sustainedNotes);
                    }
                }
                return;
            }

            //set the c6Held modifier state
            if (noteOn.NoteNumber == 84)
            {
                c6Held = true;
                // Send C6 normally on channel 1 unless a c6 modifier mode is checked
                if (!rbC6Modifier24tet.Checked && !rbC6Sustain.Checked)
                {
                    SendRawNoteOn(1, 84, noteOn.Velocity);
                }
                return;
            }

            // In C6 Sustain mode with b5 held, mute the note but store its target
            if (rbC6Sustain.Checked && b5Held)
            {
                lock (b5Lock)
                {
                    b5TargetNotes.Add(noteOn.NoteNumber);
                }
                return;
            }

            // In C6 Sustain mode, every note gets its own MPE channel
            if (rbC6Sustain.Checked)
            {
                int channel;
                lock (channelLock)
                {
                    if (freeChannels.Count == 0)
                        return;
                    channel = freeChannels.Dequeue();
                    noteToChannel[noteOn.NoteNumber] = channel;
                }

                channelCurrentBend[channel] = PitchBendCenter;
                SendRawPitchBend(channel, PitchBendCenter);
                SendRawNoteOn(channel, noteOn.NoteNumber, noteOn.Velocity);

                if (c6Held)
                {
                    lock (sustainLock)
                    {
                        sustainedNotes.Add((channel, noteOn.NoteNumber));
                    }
                }
                return;
            }

            double cents = getCentsForNote(noteOn.NoteNumber);

            // Passthrough: no MPE, just forward on channel 1
            if (cents == 0.0)
            {
                SendRawNoteOn(1, noteOn.NoteNumber, noteOn.Velocity);
                return;
            }

            {
                int channel;
                lock (channelLock)
                {
                    if (freeChannels.Count == 0)
                        return;
                    channel = freeChannels.Dequeue();
                    noteToChannel[noteOn.NoteNumber] = channel;
                }

                // This synth needs: note-on first, then bend
                SendRawNoteOn(channel, noteOn.NoteNumber, noteOn.Velocity);
                int bend = BendFromCents(cents);
                SendRawPitchBend(channel, bend);
                channelCurrentBend[channel] = bend;
            }
        }

        private void ProcessNoteOff(NoteEvent noteOff)
        {
            if (midiOut == null) return;

            //handle b5 modifier key release (note 83) in C6 Sustain mode
            if (noteOff.NoteNumber == 83 && rbC6Sustain.Checked)
            {
                b5Held = false;
                BendActiveNotesToTargets();
                return;
            }

            //reset c6Held modifier state
            if (noteOff.NoteNumber == 84)
            {
                c6Held = false;

                // In C6 Sustain mode, release all sustained notes when c6 is released
                if (rbC6Sustain.Checked)
                {
                    StopAllGlides();
                    ReleaseSustainedNotes();
                    return;
                }

                // Send C6 normally on channel 1 unless a c6 modifier mode is checked
                if (!rbC6Modifier24tet.Checked)
                {
                    SendRawNoteOff(1, 84);
                }
                return;
            }

            // In C6 Sustain mode, suppress note-off while c6 is held
            if (rbC6Sustain.Checked && c6Held)
            {
                return;
            }

            // In C6 Sustain mode with b5 held, ignore note-offs for muted target notes
            if (rbC6Sustain.Checked && b5Held)
            {
                return;
            }

            // If it was a passthrough note (no entry in dict), send note-off on ch1
            if (!noteToChannel.TryRemove(noteOff.NoteNumber, out int channel))
            {
                SendRawNoteOff(1, noteOff.NoteNumber);
                return;
            }

            // Note-off first, then reset bend silently
            SendRawNoteOff(channel, noteOff.NoteNumber);
            SendRawPitchBend(channel, PitchBendCenter);
            channelCurrentBend.TryRemove(channel, out _);

            lock (channelLock)
            {
                freeChannels.Enqueue(channel);
            }
        }

        private void BendActiveNotesToTargets()
        {
            lock (b5Lock)
            {
                // pair active notes with target notes in order
                int count = Math.Min(b5ActiveNotes.Count, b5TargetNotes.Count);
                for (int i = 0; i < count; i++)
                {
                    var (channel, originalNote) = b5ActiveNotes[i];
                    int targetNote = b5TargetNotes[i];

                    // total bend from original note to target note in cents
                    double targetCents = (targetNote - originalNote) * 100.0;
                    int targetBend = BendFromCents(targetCents);

                    // glide from wherever the channel currently is
                    int startBend = channelCurrentBend.GetValueOrDefault(channel, PitchBendCenter);
                    StartGlide(channel, startBend, targetBend);
                }

                b5TargetNotes.Clear();
                b5ActiveNotes.Clear();
            }
        }

        private void StartGlide(int channel, int startBend, int targetBend)
        {
            int totalSteps = GlideDurationMs / GlideIntervalMs;
            int step = 0;

            System.Threading.Timer? timer = null;
            timer = new System.Threading.Timer(_ =>
            {
                step++;
                if (step >= totalSteps)
                {
                    SendRawPitchBend(channel, targetBend);
                    channelCurrentBend[channel] = targetBend;
                    timer?.Dispose();
                    lock (glideLock)
                    {
                        glideTimers.Remove(timer!);
                    }
                    return;
                }

                double t = (double)step / totalSteps;
                int bend = startBend + (int)((targetBend - startBend) * t);
                SendRawPitchBend(channel, bend);
                channelCurrentBend[channel] = bend;
            }, null, GlideIntervalMs, GlideIntervalMs);

            lock (glideLock)
            {
                glideTimers.Add(timer);
            }
        }

        private void StopAllGlides()
        {
            lock (glideLock)
            {
                foreach (var timer in glideTimers)
                    timer.Dispose();
                glideTimers.Clear();
            }
        }

        private void ReleaseSustainedNotes()
        {
            lock (sustainLock)
            {
                foreach (var (channel, noteNumber) in sustainedNotes)
                {
                    SendRawNoteOff(channel, noteNumber);

                    // If it used an MPE channel, reset bend and return channel to pool
                    if (channel >= FirstVoiceChannel && channel <= LastVoiceChannel)
                    {
                        SendRawPitchBend(channel, PitchBendCenter);
                        channelCurrentBend.TryRemove(channel, out _);
                        noteToChannel.TryRemove(noteNumber, out _);

                        lock (channelLock)
                        {
                            freeChannels.Enqueue(channel);
                        }
                    }
                }
                sustainedNotes.Clear();
            }
        }

        private int BendFromCents(double cents)
        {
            double semitoneFraction = cents / 100.0;
            double proportion = semitoneFraction / PitchBendRangeSemitones;

            return Math.Clamp(
                PitchBendCenter + (int)(8192 * proportion),
                0,
                16383);
        }

        private void SendRawNoteOn(int channel, int note, int velocity)
        {
            if (midiOut == null) return;
            int ch = channel - 1;
            int raw = (0x90 | ch) | (note << 8) | (velocity << 16);
            midiOut.Send(raw);
        }

        private void SendRawNoteOff(int channel, int note)
        {
            if (midiOut == null) return;
            int ch = channel - 1;
            int raw = (0x80 | ch) | (note << 8);
            midiOut.Send(raw);
        }

        private void SendRawPitchBend(int channel, int bendValue)
        {
            if (midiOut == null) return;
            int ch = channel - 1;
            int lsb = bendValue & 0x7F;
            int msb = (bendValue >> 7) & 0x7F;
            int raw = (0xE0 | ch) | (lsb << 8) | (msb << 16);
            midiOut.Send(raw);
        }

        private void StopMidi()
        {
            midiIn?.Stop();
            midiIn?.Dispose();
            midiIn = null;

            StopAllGlides();

            if (midiOut != null)
            {
                foreach (var kvp in noteToChannel)
                {
                    SendRawNoteOff(kvp.Value, kvp.Key);
                    SendRawPitchBend(kvp.Value, PitchBendCenter);
                }

                ReleaseSustainedNotes();

                midiOut.Dispose();
                midiOut = null;
            }

            noteToChannel.Clear();
            channelCurrentBend.Clear();

            lock (channelLock)
            {
                freeChannels.Clear();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopMidi();
            base.OnFormClosing(e);
        }
    }
}