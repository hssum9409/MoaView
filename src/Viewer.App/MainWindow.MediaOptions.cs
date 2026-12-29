using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Viewer.App;

public partial class MainWindow
{
    private void BuildMediaOptions()
    {
        MediaKeyOptions.Children.Clear();
        var browse = AddChoice("← →  좌우 방향키", [0, 1, 2], (int)_settings.MediaArrows,
            value => value switch { 0 => "자동", 1 => "즉시 탐색", _ => "파일 이동" },
            value => _settings.MediaArrows = (MediaArrowMode)value);
        MediaKeyOptions.Children.Add(new TextBlock
        {
            Text = "자동 선택 시 사진에서 넘어온 영상은 10초 시청 후 탐색으로 바뀝니다.",
            TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 6, 0, 2)
        });
        var interval = AddChoice("기본 이동 시간 (초)", ViewerSettings.SeekChoices, _settings.SeekSeconds,
            value => value.ToString(), value => _settings.SeekSeconds = value);
        interval.IsEnabled = _settings.MediaArrows != MediaArrowMode.Files;
        browse.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, _) => interval.IsEnabled = _settings.MediaArrows != MediaArrowMode.Files));
        AddChoice("Shift + ← →  세밀한 이동 (초)", ViewerSettings.FineSeekChoices, _settings.FineSeekSeconds,
            value => value.ToString(), value => _settings.FineSeekSeconds = value);
        AddChoice("↑ ↓  음량 조절 단위 (%)", ViewerSettings.VolumeChoices, _settings.VolumeStep,
            value => value.ToString(), value => _settings.VolumeStep = value);
        UpdateSeekButtons();
    }

    private UniformGrid AddChoice(string label, int[] choices, int selected, Func<int, string> caption, Action<int> choose)
    {
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(-2, 4, -2, 0) };
        MediaKeyOptions.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 7, 0, 0) });
        MediaKeyOptions.Children.Add(row);
        foreach (int value in choices)
        {
            var button = new Button
            {
                Content = caption(value), Height = 29, MinWidth = 0, Padding = new Thickness(0),
                Margin = new Thickness(2, 0, 2, 0), FontSize = 12
            };
            button.Click += (_, _) =>
            {
                choose(value);
                Highlight(value);
                UpdateSeekButtons();
                QueueSave();
            };
            row.Children.Add(button);
        }
        Highlight(selected);
        return row;

        void Highlight(int current)
        {
            for (int i = 0; i < choices.Length; i++)
            {
                var item = (Button)row.Children[i];
                bool on = choices[i] == current;
                item.Background = BrushOf(on ? "Pinned" : "Line");
                item.Foreground = BrushOf(on ? "Accent" : "Light");
                item.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
                AutomationProperties.SetName(item, $"{label} {item.Content}" + (on ? " 선택됨" : ""));
            }
        }
    }

    private void UpdateSeekButtons()
    {
        int seconds = _settings.FineSeekSeconds;
        SeekBackButton.Content = $"−{seconds}";
        SeekForwardButton.Content = $"+{seconds}";
        SeekBackButton.ToolTip = $"{seconds}초 뒤로 (Shift+←)";
        SeekForwardButton.ToolTip = $"{seconds}초 앞으로 (Shift+→)";
        AutomationProperties.SetName(SeekBackButton, $"{seconds}초 뒤로");
        AutomationProperties.SetName(SeekForwardButton, $"{seconds}초 앞으로");
    }
}
