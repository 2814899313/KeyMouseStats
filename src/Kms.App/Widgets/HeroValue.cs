using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Kms.App.Pages;
using PrimitiveText = Kms.Render.Primitives.TextBlock;

namespace Kms.App.Widgets;

/// <summary>等宽数字与低明度小单位共用基线；按真实字形宽度收敛，避免长时长挤到图标。</summary>
internal sealed class HeroValue : UserControl
{
    private static readonly FontFeatureCollection Tabular = FontFeatureCollection.Parse("tnum");
    private readonly TextBlock _text;
    private readonly Color _tone;
    private readonly List<(Run Run, bool Numeric)> _runs = [];
    private string _value = "";
    private double _targetSize = 36;

    public HeroValue(string value, Color tone)
    {
        _tone = tone;
        _text = new TextBlock
        {
            FontFamily = new FontFamily(PrimitiveText.NumericFamily),
            FontFeatures = Tabular,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Content = _text;
        ClipToBounds = true;
        Value = value;
        SizeChanged += (_, _) => Fit();
    }

    public string Value
    {
        get => _value;
        set
        {
            if (string.Equals(_value, value, StringComparison.Ordinal) && _runs.Count > 0)
            {
                return;
            }

            _value = value ?? "";
            bool numericValue = _value.Length > 0 && (char.IsDigit(_value[0]) || _value[0] is '+' or '-');
            _text.Inlines!.Clear();
            _runs.Clear();
            for (int start = 0; start < _value.Length;)
            {
                bool numeric = !numericValue || IsNumeric(_value[start]);
                int end = start + 1;
                while (end < _value.Length && (!numericValue || IsNumeric(_value[end])) == numeric)
                {
                    end++;
                }

                Run run = new(_value[start..end])
                {
                    FontFamily = new FontFamily(numeric ? PrimitiveText.NumericFamily : PrimitiveText.DefaultFamily),
                    FontWeight = numeric ? FontWeight.Bold : FontWeight.Medium,
                    Foreground = PageKit.Brush(numeric ? _tone : PageKit.Alpha(PageKit.T.Muted, 0.88))
                };
                _runs.Add((run, numeric));
                _text.Inlines.Add(run);
                start = end;
            }

            AutomationProperties.SetName(this, _value);
            ToolTip.SetTip(this, _value);
            Fit();
        }
    }

    public void SetSize(double size)
    {
        if (Math.Abs(_targetSize - size) < 0.1)
        {
            return;
        }

        _targetSize = size;
        Fit();
    }

    private static bool IsNumeric(char c) => char.IsDigit(c) || c is '.' or ',' or ':' or '+' or '-' or '/' or '×';

    private void Fit()
    {
        double size = _targetSize;
        double desiredWidth = 0;
        foreach ((Run run, bool numeric) in _runs)
        {
            FormattedText measure = PrimitiveText.Create(run.Text ?? "", numeric ? size : size * 0.36,
                run.Foreground!, numeric ? PrimitiveText.NumericFamily : PrimitiveText.DefaultFamily,
                numeric ? FontWeight.Bold : FontWeight.Medium);
            measure.SetFontFeatures(Tabular);
            desiredWidth += measure.WidthIncludingTrailingWhitespace;
        }

        double scale = Bounds.Width > 0 && desiredWidth > 0
            ? Math.Min(1, Math.Max(1, Bounds.Width - 2) / desiredWidth)
            : 1;
        if (Bounds.Height > 0)
        {
            scale = Math.Min(scale, Bounds.Height / (size * 1.34));
        }

        size = Math.Max(9, size * scale);
        _text.FontSize = size;
        foreach ((Run run, bool numeric) in _runs)
        {
            run.FontSize = numeric ? size : Math.Max(7, size * 0.36);
        }
    }
}
