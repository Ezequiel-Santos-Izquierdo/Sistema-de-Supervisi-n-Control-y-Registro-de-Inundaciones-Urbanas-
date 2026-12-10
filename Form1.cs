using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Text.RegularExpressions;

namespace WaterPumpMonitor;

public sealed class Form1 : Form
{
    private SerialPort? port;
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 2000 };
    private readonly Queue<int> samples = new();
    private readonly ComboBox ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly Button connect = new() { Text = "Conectar", Width = 120, Height = 34 };
    private readonly Button refresh = new() { Text = "Actualizar COM", Width = 120, Height = 34 };
    private readonly Button calibrate = new() { Text = "CALIBRAR SENSOR SECO (C)", Width = 220, Height = 42, Enabled = false };
    private readonly Label connection = new() { Text = "DESCONECTADO", AutoSize = true, ForeColor = Color.Firebrick, Font = new Font("Segoe UI", 10, FontStyle.Bold) };
    private readonly Label sensorValue = ValueLabel("----", 25);
    private readonly Label dryValue = ValueLabel("----", 20);
    private readonly Label thresholdValue = ValueLabel("----", 20);
    private readonly Label lastLine = new() { Text = "Esperando datos del STM32...", AutoSize = true, ForeColor = Color.DimGray };
    private readonly Label waterLevelText = new() { Text = "SIN LECTURA", AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = Color.DimGray };
    private readonly ProgressBar waterLevelBar = new() { Minimum = 0, Maximum = 100, Value = 0, Dock = DockStyle.Fill };
    private readonly Label alertBanner = new() { Text = "ESPERANDO DATOS DEL SENSOR", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11, FontStyle.Bold), BackColor = Color.LightGray, ForeColor = Color.DimGray };
    private readonly ProgressBar sensorBar = new() { Minimum = 0, Maximum = 4095, Dock = DockStyle.Fill };
    private readonly RichTextBox log = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(18, 27, 42), ForeColor = Color.LightGreen, Font = new Font("Consolas", 9) };
    private readonly SensorGraph graph = new() { Dock = DockStyle.Fill };
    private static readonly Regex Pattern = new(
        @"Sensor:\s*(\d+)\s*\|\s*Seco:\s*(\d+)\s*\|\s*ON>=\s*(\d+)\s*\|\s*Bomba:\s*(ON|OFF)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Form1()
    {
        Text = "Monitor de nivel de agua | STM32F411CEU6";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 650);
        Size = new Size(1120, 780);
        BackColor = Color.FromArgb(239, 243, 249);
        Font = new Font("Segoe UI", 9.5f);
        BuildUi();
        RefreshPorts();
        refresh.Click += (_, _) => RefreshPorts();
        connect.Click += (_, _) => ToggleConnection();
        calibrate.Click += (_, _) => SendCalibration();
        refreshTimer.Tick += (_, _) => { if (port?.IsOpen != true) RefreshPorts(); };
        refreshTimer.Start();
    }

    private static Label ValueLabel(string text, float size) =>
        new() { Text = text, AutoSize = true, Font = new Font("Segoe UI", size, FontStyle.Bold), ForeColor = Color.FromArgb(35, 55, 85) };

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 175));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 43, 70) };
        header.Controls.Add(new Label { Text = "MONITOR DE NIVEL DE AGUA", ForeColor = Color.White, Font = new Font("Segoe UI", 21, FontStyle.Bold), AutoSize = true, Location = new Point(20, 10) });
        header.Controls.Add(new Label { Text = "STM32F411CEU6 BlackPill  |  Sensor PA4", ForeColor = Color.LightSteelBlue, AutoSize = true, Location = new Point(23, 51) });
        root.Controls.Add(header, 0, 0);

        var comm = MakeCard("COMUNICACIÓN USB-SERIAL");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 15, 4, 2), WrapContents = false };
        flow.Controls.Add(new Label { Text = "Puerto COM:", AutoSize = true, Margin = new Padding(0, 9, 5, 0) });
        flow.Controls.Add(ports); flow.Controls.Add(refresh); flow.Controls.Add(connect);
        flow.Controls.Add(new Label { Text = "115200 baudios · 8N1", AutoSize = true, Margin = new Padding(12, 9, 5, 0), ForeColor = Color.DimGray });
        flow.Controls.Add(connection); comm.Controls.Add(flow); root.Controls.Add(comm, 0, 1);

        var metrics = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 8, 0, 4) };
        for (int i = 0; i < 2; i++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        metrics.Controls.Add(Metric("LECTURA SENSOR (ADC)", sensorValue, "Rango 0–4095"), 0, 0);
        metrics.Controls.Add(Metric("VALOR EN SECO", dryValue, "Referencia calibrada"), 1, 0);
        root.Controls.Add(metrics, 0, 2);

        var levelCard = MakeCard("NIVEL RELATIVO DE AGUA Y ALERTA");
        var levelLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Padding = new Padding(8, 4, 8, 4) };
        levelLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
        levelLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        levelLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        waterLevelText.Dock = DockStyle.Fill;
        waterLevelText.TextAlign = ContentAlignment.MiddleCenter;
        levelLayout.Controls.Add(waterLevelText, 0, 0);
        levelLayout.Controls.Add(waterLevelBar, 1, 0);
        levelLayout.Controls.Add(alertBanner, 2, 0);
        levelCard.Controls.Add(levelLayout);
        root.Controls.Add(levelCard, 0, 3);

        var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        var graphCard = MakeCard("TENDENCIA DEL SENSOR");
        var graphLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(9) };
        graphLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        graphLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        graphLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        graphLayout.Controls.Add(new Label { Text = "Nivel ADC", AutoSize = true, ForeColor = Color.DimGray }, 0, 0);
        graphLayout.Controls.Add(sensorBar, 0, 1); graphLayout.Controls.Add(graph, 0, 2);
        graphCard.Controls.Add(graphLayout); lower.Controls.Add(graphCard, 0, 0);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(8, 0, 0, 0) };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var action = MakeCard("CONTROL");
        var actionFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        StyleButton(calibrate, Color.RoyalBlue); actionFlow.Controls.Add(calibrate); action.Controls.Add(actionFlow);
        right.Controls.Add(action, 0, 0);
        var status = MakeCard("ÚLTIMO DATO");
        lastLine.Dock = DockStyle.Fill; lastLine.TextAlign = ContentAlignment.MiddleLeft; lastLine.Padding = new Padding(8, 0, 0, 0);
        status.Controls.Add(lastLine); right.Controls.Add(status, 0, 1);
        var logCard = MakeCard("REGISTRO SERIAL");
        var logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(7) };
        var clear = new Button { Text = "Limpiar registro", Dock = DockStyle.Bottom, Height = 29 };
        clear.Click += (_, _) => log.Clear();
        logPanel.Controls.Add(log); logPanel.Controls.Add(clear); logCard.Controls.Add(logPanel);
        right.Controls.Add(logCard, 0, 2);
        lower.Controls.Add(right, 1, 0); root.Controls.Add(lower, 0, 4);
    }

    private static Panel MakeCard(string heading)
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(9), Margin = new Padding(4), BorderStyle = BorderStyle.FixedSingle };
        p.Controls.Add(new Label { Text = heading, Dock = DockStyle.Top, Height = 24, ForeColor = Color.FromArgb(52, 72, 100), Font = new Font("Segoe UI", 9, FontStyle.Bold) });
        return p;
    }

    private static Panel Metric(string heading, Label value, string note)
    {
        var p = MakeCard(heading);
        value.Location = new Point(12, 42);
        p.Controls.Add(value);
        p.Controls.Add(new Label { Text = note, AutoSize = true, ForeColor = Color.Gray, Location = new Point(13, 91) });
        return p;
    }

    private static void StyleButton(Button b, Color c)
    {
        b.BackColor = c; b.ForeColor = Color.White; b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0; b.Font = new Font("Segoe UI", 9, FontStyle.Bold);
    }

    private void RefreshPorts()
    {
        string? old = ports.SelectedItem?.ToString();
        string[] found = SerialPort.GetPortNames().OrderBy(x => x).ToArray();
        ports.Items.Clear(); ports.Items.AddRange(found);
        if (old != null && found.Contains(old)) ports.SelectedItem = old;
        else if (found.Length > 0) ports.SelectedIndex = 0;
        WriteLog("INFO", found.Length == 0 ? "No se encontraron puertos COM." : "Puertos COM actualizados.");
    }

    private void ToggleConnection()
    {
        if (port?.IsOpen == true) { Disconnect(); return; }
        if (ports.SelectedItem is not string name) { MessageBox.Show("Selecciona el puerto COM de la BlackPill."); return; }
        try
        {
            var p = new SerialPort(name, 115200, Parity.None, 8, StopBits.One)
            { NewLine = "\n", DtrEnable = true, RtsEnable = true, ReadTimeout = 1000, WriteTimeout = 1000 };
            p.DataReceived += Port_DataReceived;
            port = p; p.Open();
            connect.Text = "Desconectar"; connect.BackColor = Color.Firebrick; connect.ForeColor = Color.White;
            ports.Enabled = refresh.Enabled = false; calibrate.Enabled = true;
            connection.Text = "CONECTADO"; connection.ForeColor = Color.DarkGreen;
            WriteLog("INFO", $"Conectado a {name}, 115200 baudios.");
        }
        catch (Exception ex)
        {
            try { port?.Dispose(); } catch { }
            port = null; WriteLog("ERROR", ex.Message);
            MessageBox.Show("No se pudo abrir el puerto:\n" + ex.Message);
        }
    }

    private void Disconnect()
    {
        var old = port; port = null;
        if (old != null)
        {
            try { old.DataReceived -= Port_DataReceived; if (old.IsOpen) old.Close(); }
            catch { }
            finally { old.Dispose(); }
        }
        if (IsDisposed) return;
        connect.Text = "Conectar"; connect.BackColor = SystemColors.Control; connect.ForeColor = SystemColors.ControlText;
        ports.Enabled = refresh.Enabled = true; calibrate.Enabled = false;
        connection.Text = "DESCONECTADO"; connection.ForeColor = Color.Firebrick;
        WriteLog("INFO", "Puerto desconectado.");
    }

    private void SendCalibration()
    {
        try
        {
            if (port?.IsOpen != true) return;
            port.Write("c");
            WriteLog("TX", "c - solicitud de calibración en seco");
        }
        catch (Exception ex) { WriteLog("ERROR", ex.Message); }
    }

    private void Port_DataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            string line = ((SerialPort)sender).ReadLine().Trim();
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            BeginInvoke(new Action(() => ProcessLine(line)));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
        catch (TimeoutException) { }
        catch (Exception ex)
        {
            if (!IsDisposed && IsHandleCreated)
                try { BeginInvoke(new Action(() => WriteLog("ERROR", ex.Message))); } catch (InvalidOperationException) { }
        }
    }

    private void ProcessLine(string line)
    {
        if (line.Length == 0) return;
        WriteLog("RX", Regex.Replace(line, @"\s*\|\s*Bomba:\s*(ON|OFF)", "", RegexOptions.IgnoreCase));
        Match m = Pattern.Match(line);
        if (!m.Success) { lastLine.Text = "Mensaje: " + line; return; }
        int sensor = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int dry = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        int threshold = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        bool on = m.Groups[4].Value.Equals("ON", StringComparison.OrdinalIgnoreCase);
        sensorValue.Text = sensor.ToString(CultureInfo.InvariantCulture);
        dryValue.Text = dry.ToString(CultureInfo.InvariantCulture);
        thresholdValue.Text = threshold.ToString(CultureInfo.InvariantCulture);
        sensorBar.Value = Math.Clamp(sensor, 0, 4095);
        lastLine.Text = $"Actualizado {DateTime.Now:HH:mm:ss} | Sensor {sensor}";

        // Estimación relativa basada en la referencia de calibración y el umbral.
        // No representa centímetros ni litros: el firmware no envía una calibración de depósito lleno.
        int span = Math.Max(1, threshold - dry);
        int relativeLevel = Math.Clamp((sensor - dry) * 100 / span, 0, 100);
        waterLevelBar.Value = relativeLevel;
        waterLevelText.Text = relativeLevel + "%\nRELATIVO";

        if (on)
        {
            alertBanner.Text = "AGUA DETECTADA";
            alertBanner.BackColor = Color.FromArgb(214, 244, 224);
            alertBanner.ForeColor = Color.DarkGreen;
            waterLevelText.ForeColor = Color.DarkGreen;
        }
        else if (sensor <= dry + 80)
        {
            alertBanner.Text = "ALERTA · NIVEL DE AGUA BAJO";
            alertBanner.BackColor = Color.FromArgb(255, 220, 220);
            alertBanner.ForeColor = Color.DarkRed;
            waterLevelText.ForeColor = Color.DarkRed;
        }
        else
        {
            alertBanner.Text = "ESPERANDO · NIVEL DE AGUA";
            alertBanner.BackColor = Color.FromArgb(255, 242, 204);
            alertBanner.ForeColor = Color.DarkGoldenrod;
            waterLevelText.ForeColor = Color.DarkGoldenrod;
        }

        samples.Enqueue(sensor);
        while (samples.Count > 100) samples.Dequeue();
        graph.SetSamples(samples.ToArray());
    }

    private void WriteLog(string type, string message)
    {
        if (IsDisposed || !IsHandleCreated) return;
        log.AppendText($"[{DateTime.Now:HH:mm:ss}] [{type}] {message}{Environment.NewLine}");
        log.SelectionStart = log.TextLength; log.ScrollToCaret();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        refreshTimer.Stop(); refreshTimer.Dispose(); Disconnect();
        base.OnFormClosing(e);
    }
}

internal sealed class SensorGraph : Control
{
    private int[] values = Array.Empty<int>();
    public SensorGraph() { BackColor = Color.White; DoubleBuffered = true; MinimumSize = new Size(180, 100); }
    public void SetSamples(int[] data) { values = data; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int left = 42, right = Width - 10, top = 10, bottom = Height - 24;
        if (right <= left || bottom <= top) return;
        using var grid = new Pen(Color.Gainsboro);
        using var axis = new Pen(Color.Gray);
        using var brush = new SolidBrush(Color.DimGray);
        using var font = new Font("Segoe UI", 8);
        for (int i = 0; i <= 4; i++)
        {
            int y = top + (bottom - top) * i / 4;
            g.DrawLine(grid, left, y, right, y);
            g.DrawString((4095 - i * 4095 / 4).ToString(), font, brush, 1, y - 8);
        }
        g.DrawLine(axis, left, top, left, bottom); g.DrawLine(axis, left, bottom, right, bottom);
        if (values.Length < 2) return;
        PointF[] pts = values.Select((v, i) => new PointF(
            left + (right - left) * i / Math.Max(1, values.Length - 1),
            bottom - (bottom - top) * Math.Clamp(v, 0, 4095) / 4095f)).ToArray();
        using var line = new Pen(Color.RoyalBlue, 2);
        g.DrawLines(line, pts);
    }
}
