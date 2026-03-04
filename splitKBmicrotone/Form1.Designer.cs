namespace splitKBmicrotone
{
    partial class Form1
    {
        private System.ComponentModel.IContainer components = null;
        private ComboBox cmbMidiIn;
        private ComboBox cmbMidiOut;
        private Button btnStart;
        private Label lblMidiIn;
        private Label lblMidiOut;
        private RadioButton rbPassthrough;
        private RadioButton rbQuarterToneUp;
        private RadioButton rbC6Modifier24tet;
        private RadioButton rbJustIntonationC;
        private RadioButton rbHarmonicCascade;
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code
        private void InitializeComponent()
        {
            this.cmbMidiIn = new ComboBox();
            this.cmbMidiOut = new ComboBox();
            this.btnStart = new Button();
            this.lblMidiIn = new Label();
            this.lblMidiOut = new Label();
            this.rbPassthrough = new RadioButton();
            this.rbQuarterToneUp = new RadioButton();
            this.rbC6Modifier24tet = new RadioButton();
            this.rbJustIntonationC = new RadioButton();
            this.rbHarmonicCascade = new RadioButton();
            this.SuspendLayout();
            this.lblMidiIn.Location = new Point(20, 20);
            this.lblMidiIn.Size = new Size(80, 23);
            this.lblMidiIn.Text = "MIDI In:";
            this.cmbMidiIn.Location = new Point(100, 17);
            this.cmbMidiIn.Size = new Size(250, 23);
            this.cmbMidiIn.DropDownStyle = ComboBoxStyle.DropDownList;
            this.lblMidiOut.Location = new Point(20, 55);
            this.lblMidiOut.Size = new Size(80, 23);
            this.lblMidiOut.Text = "MIDI Out:";
            this.cmbMidiOut.Location = new Point(100, 52);
            this.cmbMidiOut.Size = new Size(250, 23);
            this.cmbMidiOut.DropDownStyle = ComboBoxStyle.DropDownList;
            this.rbPassthrough.Location = new Point(20, 90);
            this.rbPassthrough.Size = new Size(100, 23);
            this.rbPassthrough.Text = "Passthrough";
            this.rbPassthrough.Checked = true;
            this.rbQuarterToneUp.Location = new Point(130, 90);
            this.rbQuarterToneUp.Size = new Size(120, 23);
            this.rbQuarterToneUp.Text = "Quarter Tone Up";
            this.rbC6Modifier24tet.Location = new Point(260, 90);
            this.rbC6Modifier24tet.Size = new Size(120, 23);
            this.rbC6Modifier24tet.Text = "C6 Mod 24-TET";
            this.rbJustIntonationC.Location = new Point(20, 115);
            this.rbJustIntonationC.Size = new Size(140, 23);
            this.rbJustIntonationC.Text = "Just Intonation (C)";
            this.rbHarmonicCascade.Location = new Point(170, 115);
            this.rbHarmonicCascade.Size = new Size(140, 23);
            this.rbHarmonicCascade.Text = "Harmonic Cascade";
            this.btnStart.Location = new Point(100, 150);
            this.btnStart.Size = new Size(100, 30);
            this.btnStart.Text = "Start";
            this.btnStart.Click += btnStart_Click;
            this.AutoScaleMode = AutoScaleMode.Font;
            this.ClientSize = new Size(400, 200);
            this.Controls.Add(this.lblMidiIn);
            this.Controls.Add(this.cmbMidiIn);
            this.Controls.Add(this.lblMidiOut);
            this.Controls.Add(this.cmbMidiOut);
            this.Controls.Add(this.rbPassthrough);
            this.Controls.Add(this.rbQuarterToneUp);
            this.Controls.Add(this.rbC6Modifier24tet);
            this.Controls.Add(this.rbJustIntonationC);
            this.Controls.Add(this.rbHarmonicCascade);
            this.Controls.Add(this.btnStart);
            this.Text = "Split KB Microtone";
            this.ResumeLayout(false);
        }

        #endregion
    }
}
