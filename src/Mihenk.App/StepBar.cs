using System.Runtime.InteropServices;

namespace Mihenk.App;

/// <summary>The small window that stays on top while steps are recorded. It does not appear in the pictures.</summary>
internal sealed class StepBar : Form
{
    private readonly Label _text;
    private readonly bool _turkish;

    public event EventHandler? Finished;

    public StepBar(bool turkish)
    {
        _turkish = turkish;
        Text = "Mihenk";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(25, 25, 28);
        ForeColor = Color.FromArgb(236, 236, 239);
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = LogicalToDeviceUnits(new Size(330, 46));
        _text = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(LogicalToDeviceUnits(new Point(16, 0)), LogicalToDeviceUnits(new Size(210, 46))) };
        var stop = new Button { Text = turkish ? "Bitir" : "Finish", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(224, 178, 92), ForeColor = Color.FromArgb(25, 25, 28), Bounds = new Rectangle(LogicalToDeviceUnits(new Point(240, 8)), LogicalToDeviceUnits(new Size(78, 30))) };
        stop.FlatAppearance.BorderSize = 0;
        stop.Click += (_, e) => Finished?.Invoke(this, e);
        Controls.AddRange([_text, stop]);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Right - Width - LogicalToDeviceUnits(18), area.Bottom - Height - LogicalToDeviceUnits(18));
        Count(0);
    }

    protected override bool ShowWithoutActivation => true;

    private static Point LogicalToDeviceUnits(Point p, int dpi) => new(p.X * dpi / 96, p.Y * dpi / 96);
    private Point LogicalToDeviceUnits(Point p) => LogicalToDeviceUnits(p, DeviceDpi);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, 0x11); // WDA_EXCLUDEFROMCAPTURE
    }

    public void Count(int steps)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => Count(steps)); } catch (InvalidOperationException) { } return; }
        _text.Text = steps == 0 ? _turkish ? "Kayıt başladı, işini yap" : "Recording, go ahead" : _turkish ? $"Kaydediliyor, {steps} adım" : $"Recording, {steps} steps";
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
}
