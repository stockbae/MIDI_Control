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

        //volatile tuning function. takes midi note, returns pitch offset in cents
        private volatile Func<int, double> getCentsForNote = _ => 0.0;
        //state of c6 key to use as modifier key
        private volatile bool c6Held = false;

        public Form1()
        {
            InitializeComponent();
            InitializeMidi();

            rbPassthrough.CheckedChanged += (_, _) => UpdateTuningMode();
            rbQuarterToneUp.CheckedChanged += (_, _) => UpdateTuningMode();
            rbC6Modifier24tet.CheckedChanged += (_, _) => UpdateTuningMode();
            rbJustIntonationC.CheckedChanged += (_, _) => UpdateTuningMode();
            rbHarmonicCascade.CheckedChanged += (_, _) => UpdateTuningMode();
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
            else if (rbHarmonicCascade.Checked)
                getCentsForNote = Tuning_HarmonicCascade;
        }
        //array of harmonic ratios for strum method
        private static readonly (int num, int den)[] HarmonicRatios =
        {
            (3,2),
            (4,3),
            (5,4),
            (6,5),
            (7,4),
            (9,8),
            (8,5)
        };
        private readonly Random rand = new();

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

        private static double Tuning_HarmonicCascade(int midiNote) => 0.0;//unused, cascade bypasses getCentsForNote



        //track which midi note was actually sent on each channel for harmonic cascade note-off
        private readonly ConcurrentDictionary<int, int> channelToHarmonicNote = new();

        private void ProcessHarmonicCascade(NoteOnEvent noteOn)
        {
            if (midiOut == null) return;

            int baseNote = noteOn.NoteNumber;

            // Always play base note normally on channel 1
            SendRawNoteOn(1, baseNote, noteOn.Velocity);

            int extraNotes = rand.Next(4, 8); // 4–7 extra harmonic notes

            // Sort selected ratios ascending so the strum goes upward
            var selectedRatios = Enumerable.Range(0, extraNotes)
                .Select(_ => HarmonicRatios[rand.Next(HarmonicRatios.Length)])
                .OrderBy(r => (double)r.num / r.den)
                .ToArray();

            for (int i = 0; i < selectedRatios.Length; i++)
            {
                var ratio = selectedRatios[i];
                double ratioValue = (double)ratio.num / ratio.den;
                double totalCents = 1200.0 * Math.Log(ratioValue, 2);

                // Offset the MIDI note upward by whole semitones, bend the remainder
                int semitoneOffset = (int)(totalCents / 100.0);
                double remainderCents = totalCents - (semitoneOffset * 100.0);

                int harmonicNote = baseNote + semitoneOffset;
                if (harmonicNote > 127) continue;

                int channel;

                lock (channelLock)
                {
                    if (freeChannels.Count == 0)
                        return;

                    channel = freeChannels.Dequeue();
                    int key = baseNote * 10 + i;
                    noteToChannel[key] = channel;
                    channelToHarmonicNote[key] = harmonicNote;
                }

                // Stagger each harmonic for upward strum effect
                Thread.Sleep(30 * (i + 1));

                SendRawNoteOn(channel, harmonicNote, noteOn.Velocity);
                SendRawPitchBend(channel, BendFromCents(remainderCents));
            }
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
                    //block keyboard pitch bend
                    break;
            }
        }

        private void ProcessNoteOn(NoteOnEvent noteOn)
        {
            if (midiOut == null) return;

            if (rbHarmonicCascade.Checked)//harmonic strum hookup
            {
                ProcessHarmonicCascade(noteOn);
                return;
            }

            //set the c6Held modifier state
            if (noteOn.NoteNumber == 84)
            {
                c6Held = true;
                //send C6 normally on channel 1 unless c6Modifier24tet radio button is checked
                if (!rbC6Modifier24tet.Checked)
                {
                    SendRawNoteOn(1, 84, noteOn.Velocity);
                }
                return;
            }

            double cents = getCentsForNote(noteOn.NoteNumber);

            //passthrough: no MPE, just forward on channel 1
            if (cents == 0.0)
            {
                SendRawNoteOn(1, noteOn.NoteNumber, noteOn.Velocity);
                return;
            }

            int channel;

            lock (channelLock)
            {
                if (freeChannels.Count == 0)
                    return;

                channel = freeChannels.Dequeue();
                noteToChannel[noteOn.NoteNumber] = channel;
            }

            //note-on first, then bend. required order by oxi coral
            SendRawNoteOn(channel, noteOn.NoteNumber, noteOn.Velocity);
            SendRawPitchBend(channel, BendFromCents(cents));
        }

        private void ProcessNoteOff(NoteEvent noteOff)
        {
            if (midiOut == null) return;

            if (rbHarmonicCascade.Checked) //make sure all harmonic cascade notes turn off when base note is released
            {
                SendRawNoteOff(1, noteOff.NoteNumber);

                int baseNote = noteOff.NoteNumber;
                // Match keys baseNote*10+0, baseNote*10+1, baseNote*10+2
                for (int i = 0; i < 3; i++)
                {
                    int key = baseNote * 10 + i;
                    if (noteToChannel.TryRemove(key, out int ch))
                    {
                        channelToHarmonicNote.TryRemove(key, out int harmonicNote);
                        SendRawNoteOff(ch, harmonicNote);
                        SendRawPitchBend(ch, PitchBendCenter);

                        lock (channelLock)
                        {
                            freeChannels.Enqueue(ch);
                        }
                    }
                }

                return;
            }

            //reset c6Held modifier state
            if (noteOff.NoteNumber == 84)
            {
                c6Held = false;

                //send C6 normally on channel 1 unless c6Modifier24tet radio button is checked
                if (!rbC6Modifier24tet.Checked)
                {
                    SendRawNoteOff(1, 84);
                }
                return;
            }

            // If it was a passthrough note (no entry in dict), send note-off on ch1
            if (!noteToChannel.TryRemove(noteOff.NoteNumber, out int channel))
            {
                SendRawNoteOff(1, noteOff.NoteNumber);
                return;
            }

            //note-off first, then reset bend silently
            SendRawNoteOff(channel, noteOff.NoteNumber);
            SendRawPitchBend(channel, PitchBendCenter);

            lock (channelLock)
            {
                freeChannels.Enqueue(channel);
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

            if (midiOut != null)
            {
                foreach (var kvp in noteToChannel)
                {
                    SendRawNoteOff(kvp.Value, kvp.Key);
                    SendRawPitchBend(kvp.Value, PitchBendCenter);
                }

                midiOut.Dispose();
                midiOut = null;
            }

            noteToChannel.Clear();
            channelToHarmonicNote.Clear();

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