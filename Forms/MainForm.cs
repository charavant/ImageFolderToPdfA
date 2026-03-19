using ImageFolderToPdfA.Models;
using ImageFolderToPdfA.Services;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageFolderToPdfA;

public sealed class MainForm : Form
{
    private readonly TextBox _txtInputFolder = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtOutputFolder = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtTessdataFolder = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtIccProfilePath = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtLanguages = new() { Dock = DockStyle.Fill, Text = "ell+eng" };

    private readonly Button _btnBrowseInput = new() { Text = "..." };
    private readonly Button _btnBrowseOutput = new() { Text = "..." };
    private readonly Button _btnBrowseTessdata = new() { Text = "..." };
    private readonly Button _btnBrowseIcc = new() { Text = "..." };

    private readonly ComboBox _cmbEngine = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _chkOverwriteExisting = new() { Text = "Overwrite existing", AutoSize = true };
    private readonly CheckBox _chkSkipIfOutputExists = new() { Text = "Skip if output exists", AutoSize = true, Checked = true };
    private readonly CheckBox _chkEnableOcr = new() { Text = "Enable OCR (iText branch)", AutoSize = true, Checked = true };

    private readonly Button _btnStart = new() { Text = "Start", Width = 140, Height = 36 };
    private readonly Button _btnCancel = new() { Text = "Cancel", Width = 140, Height = 36, Enabled = false };

    private readonly ProgressBar _progressBar = new() { Dock = DockStyle.Fill, Minimum = 0 };
    private readonly TextBox _txtLog = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Both,
        ReadOnly = true,
        WordWrap = false
    };

    private readonly FileScannerService _scanner = new();
    private readonly IConversionService _conversionService = new HybridPdfAConversionService();

    private CancellationTokenSource? _cts;

    public MainForm()
    {
        Text = "Image Folder to PDF/A";
        Width = 1100;
        Height = 760;
        StartPosition = FormStartPosition.CenterScreen;

        _cmbEngine.DataSource = Enum.GetValues(typeof(ConversionEngine));

        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        _txtTessdataFolder.Text = Path.Combine(baseDir, "Assets", "tessdata");
        _txtIccProfilePath.Text = Path.Combine(baseDir, "Assets", "icc", "sRGB.icc");
        _txtInputFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "InputImages");
        _txtOutputFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "OutputPdfA");

        _btnBrowseInput.Click += (_, _) => BrowseFolder(_txtInputFolder);
        _btnBrowseOutput.Click += (_, _) => BrowseFolder(_txtOutputFolder);
        _btnBrowseTessdata.Click += (_, _) => BrowseFolder(_txtTessdataFolder);
        _btnBrowseIcc.Click += (_, _) => BrowseFile(_txtIccProfilePath, "ICC profile|*.icc;*.icm|All files|*.*");

        _btnStart.Click += async (_, _) => await StartConversionAsync();
        _btnCancel.Click += (_, _) => _cts?.Cancel();

        Controls.Add(BuildLayout());
    }

    private Control BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(10)
        };

        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(BuildTopPanel(), 0, 0);
        root.Controls.Add(BuildButtonsPanel(), 0, 1);
        root.Controls.Add(_txtLog, 0, 2);

        return root;
    }

    private Control BuildTopPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 8
        };

        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));

        AddRow(panel, 0, "Input Folder", _txtInputFolder, _btnBrowseInput);
        AddRow(panel, 1, "Output Folder", _txtOutputFolder, _btnBrowseOutput);
        AddRow(panel, 2, "Tessdata Folder", _txtTessdataFolder, _btnBrowseTessdata);
        AddRow(panel, 3, "ICC Profile", _txtIccProfilePath, _btnBrowseIcc);
        AddRow(panel, 4, "Languages", _txtLanguages, new Panel());

        panel.Controls.Add(new Label { Text = "Engine", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 8) }, 0, 5);
        panel.Controls.Add(_cmbEngine, 1, 5);

        var optionsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight
        };
        optionsPanel.Controls.Add(_chkSkipIfOutputExists);
        optionsPanel.Controls.Add(_chkOverwriteExisting);
        optionsPanel.Controls.Add(_chkEnableOcr);

        panel.Controls.Add(new Label { Text = "Options", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 8) }, 0, 6);
        panel.Controls.Add(optionsPanel, 1, 6);

        panel.Controls.Add(new Label { Text = "Progress", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 8) }, 0, 7);
        panel.Controls.Add(_progressBar, 1, 7);

        return panel;
    }

    private Control BuildButtonsPanel()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 10, 0, 10)
        };

        panel.Controls.Add(_btnStart);
        panel.Controls.Add(_btnCancel);

        return panel;
    }

    private static void AddRow(TableLayoutPanel panel, int rowIndex, string labelText, Control input, Control browseButton)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 8, 3, 8)
        }, 0, rowIndex);

        panel.Controls.Add(input, 1, rowIndex);
        panel.Controls.Add(browseButton, 2, rowIndex);
    }

    private void BrowseFolder(TextBox target)
    {
        using var dialog = new FolderBrowserDialog();
        dialog.SelectedPath = Directory.Exists(target.Text) ? target.Text : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            target.Text = dialog.SelectedPath;
        }
    }

    private void BrowseFile(TextBox target, string filter)
    {
        using var dialog = new OpenFileDialog();
        dialog.Filter = filter;

        if (File.Exists(target.Text))
        {
            dialog.FileName = target.Text;
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            target.Text = dialog.FileName;
        }
    }

    private AppSettings BuildSettings()
    {
        return new AppSettings
        {
            InputFolder = _txtInputFolder.Text.Trim(),
            OutputFolder = _txtOutputFolder.Text.Trim(),
            TessdataFolder = _txtTessdataFolder.Text.Trim(),
            IccProfilePath = _txtIccProfilePath.Text.Trim(),
            Languages = _txtLanguages.Text.Trim(),
            OverwriteExisting = _chkOverwriteExisting.Checked,
            SkipIfOutputExists = _chkSkipIfOutputExists.Checked,
            EnableOcr = _chkEnableOcr.Checked,
            Engine = (ConversionEngine)_cmbEngine.SelectedItem
        };
    }

    private async Task StartConversionAsync()
    {
        var settings = BuildSettings();

        if (!Directory.Exists(settings.InputFolder))
        {
            MessageBox.Show(this, "Ο φάκελος εισόδου δεν υπάρχει.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (settings.Engine == ConversionEngine.ITextPdfOcr)
        {
            if (!Directory.Exists(settings.TessdataFolder))
            {
                MessageBox.Show(this, "Ο φάκελος tessdata δεν υπάρχει.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!File.Exists(settings.IccProfilePath))
            {
                MessageBox.Show(this, "Το ICC profile δεν υπάρχει.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        Directory.CreateDirectory(settings.OutputFolder);

        var jobs = _scanner.Scan(settings);
        if (jobs.Count == 0)
        {
            MessageBox.Show(this, "Δεν βρέθηκαν υποστηριζόμενες εικόνες.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _cts = new CancellationTokenSource();
        SetUiState(isRunning: true);
        _txtLog.Clear();
        _progressBar.Value = 0;
        _progressBar.Maximum = 1;

        AppendLog($"Βρέθηκαν {jobs.Count} αρχεία.");
        AppendLog($"Engine: {settings.Engine}");

        try
        {
            var service = _conversionService;

            var outputPdfPath = Path.Combine(settings.OutputFolder, "MergedOutput.pdf");

            var batchJob = new ImageJob
            {
                SourcePaths = jobs.Select(x => x.SourcePath).ToList(),
                OutputPdfPath = outputPdfPath
            };

            AppendLog($"Ξεκινά batch μετατροπή {batchJob.SourcePaths.Count} εικόνων σε 1 PDF.");

            var result = await service.ConvertAsync(batchJob, settings, _cts.Token);

            if (result.Success)
            {
                AppendLog($"OK   {result.Duration.TotalSeconds:F2}s   {result.Message}");
                AppendLog($"Output: {result.OutputPdfPath}");
            }
            else
            {
                AppendLog($"FAIL {result.Duration.TotalSeconds:F2}s   {result.Message}");
            }

            _progressBar.Value = 1;
        }
        catch (OperationCanceledException)
        {
            AppendLog("Η διαδικασία ακυρώθηκε από τον χρήστη.");
        }
        catch (Exception ex)
        {
            AppendLog("Γενικό σφάλμα: " + ex.Message);
        }
        finally
        {
            SetUiState(isRunning: false);

            if (_cts != null)
            {
                _cts.Dispose();
                _cts = null;
            }
        }
    }
    private void SetUiState(bool isRunning)
    {
        _btnStart.Enabled = !isRunning;
        _btnCancel.Enabled = isRunning;

        _txtInputFolder.Enabled = !isRunning;
        _txtOutputFolder.Enabled = !isRunning;
        _txtTessdataFolder.Enabled = !isRunning;
        _txtIccProfilePath.Enabled = !isRunning;
        _txtLanguages.Enabled = !isRunning;

        _btnBrowseInput.Enabled = !isRunning;
        _btnBrowseOutput.Enabled = !isRunning;
        _btnBrowseTessdata.Enabled = !isRunning;
        _btnBrowseIcc.Enabled = !isRunning;

        _cmbEngine.Enabled = !isRunning;
        _chkOverwriteExisting.Enabled = !isRunning;
        _chkSkipIfOutputExists.Enabled = !isRunning;
        _chkEnableOcr.Enabled = !isRunning;
    }

    private void AppendLog(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(AppendLog), text);
            return;
        }

        var sb = new StringBuilder();
        sb.Append('[');
        sb.Append(DateTime.Now.ToString("HH:mm:ss"));
        sb.Append("] ");
        sb.AppendLine(text);

        _txtLog.AppendText(sb.ToString());
    }
}