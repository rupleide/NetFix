using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Models;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private const string EpilepsyWarning =
        "Игра содержит мигающие эффекты и не рекомендуется людям, подверженным эпилептическим припадкам. " +
        "Долгая игра может вызвать головокружение и зрительные иллюзии, делайте перерывы.";

    private Grid BuildInlineTrackSelect()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(32, 14, 22, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = FaqText("Выбор трека", 26, primary: true);
        title.FontFamily = (FontFamily)FindResource("FontAccent");
        title.FontWeight = FontWeights.Bold;
        header.Children.Add(new StackPanel { Children = { title, FaqText("Проверка продолжается в фоне", 12.5, primary: false, top: 2) } });
        var close = new Button
        {
            Style = (Style)FindResource("CloseIconButton"),
            Width = 36,
            Height = 36,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Закрыть"
        };
        close.Content = CreateCloseGlyph(close, 18);
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) =>
        {
            StopGame();
            HideGameOverlay();
        };
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        root.Children.Add(header);

        var body = new StackPanel { Margin = new Thickness(0, 14, 0, 24) };
        body.Children.Add(CreateDialogNote(EpilepsyWarning, NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08)));
        AddOverlayTrackGroup(body, "ТРЕКИ NETFIX", GetBuiltInTracks(), StartBuiltInTrackInOverlay);
        AddOverlayTrackGroup(body, "МОИ ТРЕКИ", GetUserLevelMaps(), StartUserTrackInOverlay);
        if (body.Children.Count == 1)
            body.Children.Add(GlowGroup(new StackPanel { Children = { ConnNote("Треки не найдены.") } }));

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(32, 0, 26, 0),
            Padding = new Thickness(0, 0, 6, 0),
            Content = body
        };
        UseThinScrollBars(scroll);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private void AddOverlayTrackGroup(StackPanel body, string header, IReadOnlyList<NoteMap> maps, Action<NoteMap> start)
    {
        if (maps.Count == 0) return;
        var list = new StackPanel();
        foreach (var map in maps)
        {
            if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
            list.Children.Add(OverlayTrackRow(map, start));
        }
        body.Children.Add(FaqGroupHeader(header));
        body.Children.Add(GlowGroup(list));
    }

    private Button OverlayTrackRow(NoteMap map, Action<NoteMap> start)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var cover = CoverView(map, 44, 12);
        cover.Width = 44;
        content.Children.Add(cover);

        var name = FaqText(map.Title ?? "Без названия", 14, primary: true);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var meta = FaqText($"{map.Notes?.Count ?? 0} нот · {map.Bpm:0} BPM", 12.5, primary: false, top: 2);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0), Children = { name, meta } };
        Grid.SetColumn(texts, 1);
        content.Children.Add(texts);

        var play = FaqIcon("LucidePlay", 16);
        Grid.SetColumn(play, 2);
        content.Children.Add(play);

        var row = new Button
        {
            Style = (Style)FindResource("ServiceRowButton"),
            Height = 60,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = content
        };
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Click += (_, _) => start(map);
        return row;
    }

    private void StartBuiltInTrackInOverlay(NoteMap map)
    {
        HideGameOverlay();
        ShowGameInOverlay(() =>
        {
            var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;
            string? mp3Path = null;
            try
            {
                var tempDir = Path.Combine(Path.GetTempPath(), "NetFix_Tracks", map.Title ?? "track");
                Directory.CreateDirectory(tempDir);
                using var archive = ZipFile.OpenRead(map.LevelDir!);
                var trackFile = map.TrackFile ?? "track.mp3";
                var entry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals(trackFile, StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.EndsWith(trackFile, StringComparison.OrdinalIgnoreCase));
                if (entry is not null)
                {
                    mp3Path = Path.Combine(tempDir, entry.Name);
                    entry.ExtractToFile(mp3Path, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                AppendLog($"Звук трека не распакован: {ex.Message}", "warn");
            }
            StartGame(map.Notes, mp3Path, map.Title ?? "NetFix Track", bpm);
        });
    }

    private void StartUserTrackInOverlay(NoteMap map)
    {
        HideGameOverlay();
        ShowGameInOverlay(() =>
        {
            var dir = Path.Combine(LevelsDir, map.Title ?? "level");
            var mp3 = Path.Combine(dir, map.TrackFile ?? "track.mp3");
            var bpm = map.Bpm > 0 ? map.Bpm : REFERENCE_BPM;
            StartGame(map.Notes, File.Exists(mp3) ? mp3 : null, map.Title ?? "Custom", bpm);
        });
    }
}
