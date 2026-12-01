using ContextMenuManager.Core;
using ContextMenuManager.UI;
using ContextMenuManager.UI.Controls;

namespace ContextMenuManager;

/// <summary>
/// Shows the SHA-512 and SHA-256 hashes of one file and checks them against a pasted hash.
/// Opened by the "SHA-512 hash" menu entry (<see cref="Templates.HashSwitch"/>), on its own.
/// </summary>
internal sealed class HashForm : Form
{
    private const int HashColumns = 64;

    private readonly string _path;
    private readonly CancellationTokenSource _cancel = new();

    private readonly Label _title;
    private readonly Label _details;
    private readonly Label _sha512Label;
    private readonly Label _sha256Label;
    private readonly InputBox _sha512Box;
    private readonly InputBox _sha256Box;
    private readonly ModernButton _copy512;
    private readonly ModernButton _copy256;
    private readonly Label _compareLabel;
    private readonly InputBox _compare;
    private readonly Label _resultGlyph;
    private readonly Label _resultText;
    private readonly Label _status;
    private readonly Panel _progress;
    private readonly ModernButton _closeButton;

    private FileHashes? _hashes;
    private double _progressValue;

    public HashForm(string path)
    {
        _path = path;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 460);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = Path.GetFileName(path) + " – File hash";
        Icon = Program.AppIcon;
        Theme.ApplyTo(this);

        _title = MakeLabel(Path.GetFileName(path), Theme.Text);
        _details = MakeLabel(Describe(path), Theme.TextSecondary);

        _sha512Label = MakeLabel("SHA-512", Theme.Text);
        _sha512Box = MakeHashBox(lines: 2);
        _copy512 = MakeCopyButton(() => _hashes?.Sha512);

        _sha256Label = MakeLabel("SHA-256", Theme.Text);
        _sha256Box = MakeHashBox(lines: 1);
        _copy256 = MakeCopyButton(() => _hashes?.Sha256);

        _compareLabel = MakeLabel("Compare with", Theme.Text);
        _compare = new InputBox("Paste the hash from the download page", Glyphs.Paste) { Monospace = true };
        _compare.TextChanged += (_, _) => ShowComparison();
        _resultGlyph = MakeLabel(string.Empty, Theme.TextSecondary);
        _resultText = MakeLabel(string.Empty, Theme.TextSecondary);

        _status = MakeLabel("Calculating…", Theme.TextSecondary);
        _progress = new Panel { BackColor = Theme.Background };
        _progress.Paint += PaintProgress;

        _closeButton = new ModernButton { Text = "Close", DialogResult = DialogResult.Cancel };
        _closeButton.Click += (_, _) => Close();
        CancelButton = _closeButton;

        Controls.AddRange(
        [
            _title, _details,
            _sha512Label, _copy512, _sha512Box,
            _sha256Label, _copy256, _sha256Box,
            _compareLabel, _compare, _resultGlyph, _resultText,
            _status, _progress, _closeButton,
        ]);
        ResumeLayout(false);
    }

    private int S(int logical) => LogicalToDeviceUnits(logical);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _title.Font = Theme.CreateStrongFont(Font, 1.3f);
        _sha512Label.Font = _sha256Label.Font = _compareLabel.Font = Theme.CreateStrongFont(Font);
        _resultGlyph.Font = Theme.CreateGlyphFont(Font, 1.1f);
        foreach (InputBox box in new[] { _sha512Box, _sha256Box, _compare })
        {
            box.TextBox.Font = new Font(Theme.MonoFontName, Font.Size);
        }

        FitToHashes();
        PasteHashFromClipboard();
        ShowComparison();
        _closeButton.Focus();
        _ = ComputeAsync();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(FitToHashes);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cancel.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancel.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Sizes the window so a hash box is exactly 64 characters wide: SHA-512 wraps into two even lines.</summary>
    private void FitToHashes()
    {
        Font mono = _sha256Box.TextBox.Font;
        int charWidth = TextRenderer.MeasureText(new string('0', 100), mono, Size.Empty, TextFormatFlags.NoPadding).Width / 100;
        int textWidth = charWidth * HashColumns + charWidth / 2 + S(6);
        int boxWidth = textWidth + S(20);
        int width = boxWidth + 2 * S(20);
        ClientSize = new Size(width, LayoutControls(width));
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_closeButton is not null)
        {
            LayoutControls(ClientSize.Width);
        }
    }

    /// <summary>Places every control for a window this wide and returns the height it needs.</summary>
    private int LayoutControls(int width)
    {
        int pad = S(20);
        int inner = width - 2 * pad;
        int y = pad;

        _title.Bounds = new Rectangle(pad, y, inner, S(30));
        _details.Bounds = new Rectangle(pad, _title.Bottom, inner, S(22));
        y = _details.Bottom + S(16);

        y = PlaceHash(_sha512Label, _copy512, _sha512Box, lines: 2, y);
        y = PlaceHash(_sha256Label, _copy256, _sha256Box, lines: 1, y + S(10));

        _compareLabel.Bounds = new Rectangle(pad, y + S(16), inner, S(26));
        _compare.Bounds = new Rectangle(pad, _compareLabel.Bottom + S(4), inner, S(32));
        _resultGlyph.Bounds = new Rectangle(pad, _compare.Bottom + S(8), S(22), S(22));
        _resultText.Bounds = new Rectangle(_resultGlyph.Right + S(4), _resultGlyph.Top, inner - S(26), S(22));
        y = _resultText.Bottom + S(20);

        _closeButton.Bounds = new Rectangle(width - pad - S(110), y, S(110), S(34));
        _status.Bounds = new Rectangle(pad, y, _closeButton.Left - pad - S(16), S(18));
        _progress.Bounds = new Rectangle(pad, _status.Bottom + S(4), _status.Width, S(6));
        return _closeButton.Bottom + pad;

        int PlaceHash(Label label, ModernButton copy, InputBox box, int lines, int top)
        {
            copy.Bounds = new Rectangle(width - pad - S(100), top, S(100), S(30));
            label.Bounds = new Rectangle(pad, top, copy.Left - pad, S(30));
            box.TextBox.Height = box.TextBox.Font.Height * lines + S(2);
            box.Bounds = new Rectangle(pad, copy.Bottom + S(6), inner, box.TextBox.Height + S(14));
            return box.Bottom;
        }
    }

    private async Task ComputeAsync()
    {
        var progress = new Progress<double>(value =>
        {
            _progressValue = value;
            _status.Text = $"Calculating… {value:P0}";
            _progress.Invalidate();
        });

        try
        {
            if (Directory.Exists(_path))
            {
                throw new IOException("Folders don't have a hash. Right-click a file instead.");
            }

            _hashes = await FileHasher.ComputeAsync(_path, progress, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!IsDisposed)
            {
                _status.Text = "Couldn't read the file: " + ex.Message;
                _status.ForeColor = ErrorColor;
                _status.Height = S(40);
                _progress.Visible = false;
                _sha512Box.TextBox.PlaceholderText = _sha256Box.TextBox.PlaceholderText = string.Empty;
            }

            return;
        }

        if (IsDisposed)
        {
            return;
        }

        _sha512Box.Text = _hashes.Sha512;
        _sha256Box.Text = _hashes.Sha256;
        _copy512.Enabled = _copy256.Enabled = true;
        _status.Text = "Done";
        _progress.Visible = false;
        ShowComparison();
    }

    private void ShowComparison()
    {
        string text = _compare.Text;
        (string glyph, string message, Color color) = string.IsNullOrWhiteSpace(text)
            ? (string.Empty, string.Empty, Theme.TextSecondary)
            : FileHasher.ExtractHash(text) is null
                ? (Glyphs.Warning, "That isn't a SHA-256 or SHA-512 hash.", Theme.TextSecondary)
                : _hashes is null
                    ? (Glyphs.Info, "Checking as soon as the hashes are ready…", Theme.TextSecondary)
                    : FileHasher.Compare(_hashes, text) switch
                    {
                        HashMatch.MatchesSha512 => (Glyphs.CheckMark, "Matches the SHA-512 hash. This is the file you expected.", SuccessColor),
                        HashMatch.MatchesSha256 => (Glyphs.CheckMark, "Matches the SHA-256 hash. This is the file you expected.", SuccessColor),
                        _ => (Glyphs.Close, "Doesn't match. The file is damaged or isn't the one the hash is for.", ErrorColor),
                    };

        _resultGlyph.Text = glyph;
        _resultGlyph.ForeColor = color;
        _resultText.Text = message;
        _resultText.ForeColor = color;
    }

    /// <summary>People usually copy the hash from the download page first, so start with it filled in.</summary>
    private void PasteHashFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText() is { Length: <= 4096 } text && FileHasher.ExtractHash(text) is { } hash)
            {
                _compare.Text = hash;
            }
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program has the clipboard open; the user can paste by hand.
        }
    }

    private void PaintProgress(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Background);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var track = new RectangleF(0, 0, _progress.Width, _progress.Height);
        float radius = track.Height / 2f;
        g.FillRoundedRectangle(Theme.Well, track, radius);
        if (_progressValue > 0)
        {
            g.FillRoundedRectangle(Theme.Accent, track with { Width = Math.Max(track.Height, (float)(track.Width * _progressValue)) }, radius);
        }
    }

    private static Color SuccessColor => Theme.IsDark ? Color.FromArgb(0x6C, 0xCB, 0x5F) : Color.FromArgb(0x0F, 0x7B, 0x0F);

    private static Color ErrorColor => Theme.IsDark ? Color.FromArgb(0xFF, 0x99, 0xA4) : Color.FromArgb(0xC4, 0x2B, 0x1C);

    private static string Describe(string path)
    {
        string folder = Path.GetDirectoryName(path) ?? string.Empty;
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? $"{FormatSize(info.Length)}  ·  {folder}" : folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return folder;
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes:N0} bytes" : $"{size:0.#} {units[unit]}  ({bytes:N0} bytes)";
    }

    private static Label MakeLabel(string text, Color color) => new()
    {
        Text = text,
        AutoSize = false,
        AutoEllipsis = true,
        UseMnemonic = false,
        ForeColor = color,
        BackColor = Theme.Background,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static InputBox MakeHashBox(int lines)
    {
        var box = new InputBox("Calculating…");
        box.TextBox.ReadOnly = true;
        box.TextBox.Multiline = lines > 1;
        box.TextBox.WordWrap = true;
        box.TextBox.BackColor = Theme.Surface;
        box.TextBox.ForeColor = Theme.Text;
        box.Cursor = Cursors.IBeam;
        return box;
    }

    private static ModernButton MakeCopyButton(Func<string?> hash)
    {
        var button = new ModernButton { Glyph = Glyphs.Copy, Text = "Copy", Enabled = false };
        button.Click += async (_, _) =>
        {
            if (hash() is not { } value)
            {
                return;
            }

            try
            {
                Clipboard.SetText(value);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return;
            }

            button.Text = "Copied";
            button.Glyph = Glyphs.CheckMark;
            button.Invalidate();
            await Task.Delay(1500);
            if (!button.IsDisposed)
            {
                button.Text = "Copy";
                button.Glyph = Glyphs.Copy;
                button.Invalidate();
            }
        };

        return button;
    }
}
