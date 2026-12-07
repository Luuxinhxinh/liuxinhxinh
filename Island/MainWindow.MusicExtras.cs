using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Music page extras: a wave that moves with the sound, repeat (for players that allow it through
/// Windows media controls) and a heart that keeps the tracks you like with their saved links.
/// </summary>
public partial class MainWindow
{
    private double _wavePhase, _waveAmp;

    /// <summary>Called ~30 times a second while the music page is open.</summary>
    private void UpdateMusicWave(double dt)
    {
        double w = MusicWave.ActualWidth, h = MusicWave.Height;
        if (w < 10 || double.IsNaN(h)) return;
        bool playing = _lastMedia?.IsPlaying == true;
        double peak = playing ? Math.Min(1, (_demoMedia != null ? 0.35 + 0.25 * Math.Sin(_wavePhase * 1.7) : _audio.Peak) * 1.4) : 0;
        _waveAmp += ((playing ? 2 + peak * 9 : 0.6) - _waveAmp) * Math.Min(1, dt * 8);
        _wavePhase += dt * (playing ? 3.2 + peak * 5 : 0.8);

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double mid = h / 2;
            for (double x = 0; x <= w; x += 4)
            {
                double t = x / w;
                double edge = Math.Sin(t * Math.PI);                 // calm at both ends
                double y = mid + edge * _waveAmp * (Math.Sin(t * 13 + _wavePhase) * 0.65 + Math.Sin(t * 29 - _wavePhase * 1.4) * 0.35);
                if (x == 0) c.BeginFigure(new Point(x, y), false, false);
                else c.LineTo(new Point(x, y), true, true);
            }
        }
        g.Freeze();
        MusicWave.Data = g;
    }

    /// <summary>Repeat and heart follow the current track.</summary>
    private void RefreshMusicExtras()
    {
        var m = _lastMedia;
        bool hasTrack = m != null && (m.Title.Length > 0 || m.Artist.Length > 0);

        // players that let Windows change repeat (most browsers, AIMP…) get it directly; for the rest
        // (Spotify, Yandex Music…) Atoll repeats the track itself
        bool native = _demoMedia == null && _media.CanRepeat;
        var repeat = _demoMedia != null ? Windows.Media.MediaPlaybackAutoRepeatMode.List
                   : native ? _media.Repeat
                   : _ownRepeatKey != null ? Windows.Media.MediaPlaybackAutoRepeatMode.Track : Windows.Media.MediaPlaybackAutoRepeatMode.None;
        RepeatButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        RepeatButton.Content = repeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "\uE8ED" : "\uE8EE";
        RepeatButton.Opacity = repeat is Windows.Media.MediaPlaybackAutoRepeatMode.List or Windows.Media.MediaPlaybackAutoRepeatMode.Track ? 1 : 0.45;
        RepeatButton.ToolTip = repeat switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.List => L.T("Повтор: весь список"),
            Windows.Media.MediaPlaybackAutoRepeatMode.Track => L.T("Повтор: этот трек"),
            _ => L.T("Повтор выключен"),
        };

        LikeButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        bool liked = hasTrack && _settings.LikedTracks.Contains(LikeKey(m!));
        LikeButton.Content = liked ? "\uEB52" : "\uEB51";
        LikeButton.Foreground = liked ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A)) : (Brush)FindResource("Fg");
        LikeButton.ToolTip = liked ? L.T("Убрать из избранного") : L.T("В избранное");
    }

    private static string LikeKey(MediaSnapshot m) => m.Artist.Length > 0 ? $"{m.Artist} — {m.Title}" : m.Title;

    // ---------------------------------------------------------------- Atoll's own "repeat this track"

    private string? _ownRepeatKey;           // the track being repeated, when the player can't do it itself
    private DateTime _ownRepeatActionAt;

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        Kick(1.5);
        if (_demoMedia == null && _media.CanRepeat) { _ = _media.CycleRepeat(); return; }
        var m = _lastMedia;
        if (m == null) return;
        _ownRepeatKey = _ownRepeatKey == null ? LikeKey(m) : null;
        ShowToast(_ownRepeatKey != null ? "\uE8ED" : "\uE8EE", _ownRepeatKey != null ? L.T("Повтор: этот трек") : L.T("Повтор выключен"), _ownRepeatKey);
        RefreshMusicExtras();
    }

    /// <summary>~4 times a second: keep the repeated track playing.</summary>
    private void KeepRepeating()
    {
        var key = _ownRepeatKey;
        var m = _lastMedia;
        if (key == null || m == null || _demoMedia != null) return;
        if (DateTime.Now - _ownRepeatActionAt < TimeSpan.FromSeconds(2.5)) return;
        if (LikeKey(m) == key)
        {
            // just before the end: back to the start
            if (m.IsPlaying && m.Duration > TimeSpan.FromSeconds(5) && m.Duration - m.CurrentPosition < TimeSpan.FromSeconds(1.2))
            {
                _ownRepeatActionAt = DateTime.Now;
                _ = _media.Seek(TimeSpan.Zero);
            }
        }
        else if (m.IsPlaying && m.CurrentPosition < TimeSpan.FromSeconds(4))
        {
            // the player moved on anyway (it doesn't allow jumping back): one step back
            _ownRepeatActionAt = DateTime.Now;
            _ = _media.Previous();
        }
        else _ownRepeatKey = null;   // the user picked something else: repeat ends
    }

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        var m = _lastMedia;
        if (m == null) return;
        var key = LikeKey(m);
        if (_settings.LikedTracks.Remove(key))
        {
            _settings.LikedFrom.Remove(key);
            _settings.LikedLinks.Remove(key);
            ShowToast("\uEB51", L.T("Убрано из избранного"), key);
        }
        else
        {
            _settings.LikedTracks.Insert(0, key);
            string? browserUrl = MusicSources.TryGetBrowserUrl(m.Title);
            var source = MusicSources.Find(m.AppId) ?? MusicSources.Named(m.SourceApp) ?? (PlaybackClock.SourceLeadMs(m.AppId) > 0 ? MusicSources.Find("", MusicSources.BrowserTitleWith(m.Title)) : null);
            if (source != null) _settings.LikedFrom[key] = source.Name;
            string? link = !string.IsNullOrEmpty(browserUrl)
                ? browserUrl
                : source != null ? MusicSources.SearchFor(source, key) : null;
            if (!string.IsNullOrEmpty(link)) _settings.LikedLinks[key] = link;

            if (_settings.LikedTracks.Count > 500)
            {
                var oldest = _settings.LikedTracks[^1];
                _settings.LikedFrom.Remove(oldest);
                _settings.LikedLinks.Remove(oldest);
                _settings.LikedTracks.RemoveAt(_settings.LikedTracks.Count - 1);
            }
            ShowToast("\uEB52", L.T("Đã lưu bài hát yêu thích"), key, null, new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A)));
            Character.Emote(Views.Emotion.Love);
        }
        _settings.Save();
        RefreshMusicExtras();
        if (LikedPanel.Visibility == Visibility.Visible) BuildLikedList();
    }

    private void LikedToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = LikedPanel.Visibility != Visibility.Visible;
        LikedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LikedToggle.Content = show ? "\uE711" : "\uE728";
        if (show) BuildLikedList();
    }

    private static Color SourceBadgeColor(string src) => src switch
    {
        "YouTube" => Color.FromRgb(0xEF, 0x44, 0x44),
        "SoundCloud" => Color.FromRgb(0xF9, 0x73, 0x16),
        "Spotify" => Color.FromRgb(0x22, 0xC5, 0x5E),
        "TikTok" => Color.FromRgb(0xEC, 0x48, 0x99),
        "Zing MP3" => Color.FromRgb(0xA8, 0x55, 0xF7),
        _ => Color.FromRgb(0x60, 0xA5, 0xFA),
    };

    /// <summary>Liked tracks: clean list storing saved links; hides raw URLs with a compact copy button beside each title.</summary>
    private void BuildLikedList()
    {
        LikedList.Children.Clear();

        var items = new List<(string Title, string Url, string Source)>();
        foreach (var t in _settings.LikedTracks.Take(120))
        {
            var source = MusicSources.Named(_settings.LikedFrom.GetValueOrDefault(t));
            var link = _settings.LikedLinks.GetValueOrDefault(t);
            if (string.IsNullOrEmpty(link) && source != null) link = MusicSources.SearchFor(source, t);
            var srcLabel = MusicSources.DetectSourceLabel(link, source?.Name);
            items.Add((t, link ?? "", srcLabel));
        }

        // Clean compact header
        var header = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        var countChip = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 2, 7, 2),
            Background = new SolidColorBrush(Color.FromArgb(36, 0xFF, 0x5C, 0x8A)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = items.Count.ToString(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0xA0)),
            },
        };
        DockPanel.SetDock(countChip, Dock.Right);
        header.Children.Add(countChip);

        var titleHdr = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleHdr.Children.Add(new TextBlock
        {
            Text = "\uEB52",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        });
        titleHdr.Children.Add(new TextBlock
        {
            Text = L.T("Bài hát đã thích"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Fg"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(titleHdr);
        LikedList.Children.Add(header);

        if (items.Count == 0)
        {
            LikedList.Children.Add(new Border
            {
                Background = (Brush)FindResource("TileBg"),
                BorderBrush = (Brush)FindResource("TileStroke"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(14, 14, 14, 14),
                Margin = new Thickness(0, 2, 0, 0),
                Child = new TextBlock
                {
                    Text = L.T("Bấm ♥ ở bài hát đang phát để lưu vào đây"),
                    Style = (Style)FindResource("Muted"),
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
            return;
        }

        foreach (var item in items)
        {
            var text = item.Title;
            var savedLink = item.Url;
            var srcCol = SourceBadgeColor(item.Source);

            var card = new Border
            {
                Background = (Brush)FindResource("TileBg"),
                BorderBrush = (Brush)FindResource("TileStroke"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 6, 6, 6),
                Margin = new Thickness(0, 0, 0, 5),
            };
            var row = new DockPanel();

            var delBtn = new Button
            {
                Content = "\uE711",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 9.5,
                Width = 20,
                Height = 20,
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.T("Bỏ thích"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            delBtn.SetResourceReference(Button.ForegroundProperty, "Fg3");
            delBtn.Click += (_, _) =>
            {
                _settings.LikedTracks.Remove(text);
                _settings.LikedFrom.Remove(text);
                _settings.LikedLinks.Remove(text);
                _settings.Save();
                RefreshMusicExtras();
                BuildLikedList();
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            row.Children.Add(delBtn);

            var mainRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var badge = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(34, srcCol.R, srcCol.G, srcCol.B)),
                Child = new TextBlock { Text = item.Source, FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(srcCol) },
            };
            mainRow.Children.Add(badge);

            var titleBlock = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = (Brush)FindResource("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 225,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = string.IsNullOrEmpty(savedLink) ? text : $"{text}\n{L.T("Bấm để mở link")}",
            };
            titleBlock.MouseLeftButtonUp += (_, _) =>
            {
                if (!string.IsNullOrEmpty(savedLink))
                {
                    if (_musicWeb?.CoreWebView2 != null && (savedLink.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || savedLink.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                        _ = PlayUrlInReusedWebTabAsync(savedLink, item.Source);
                    else if (MusicSources.OpenUrl(savedLink))
                        ShowToast("\uE8D6", L.T("Đang mở link đã lưu"), text);
                    return;
                }
                try { Clipboard.SetText(text); ShowToast("\uE8C8", L.T("Đã sao chép"), text); }
                catch (Exception ex) { Log.Write("liked: open: " + ex.GetType().Name + ": " + ex.Message); }
            };
            mainRow.Children.Add(titleBlock);

            var copyBtn = new Button
            {
                Content = "\uE8C8",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 9.5,
                Width = 20,
                Height = 20,
                Margin = new Thickness(4, 0, 0, 0),
                Style = (Style)FindResource("IconButton"),
                ToolTip = string.IsNullOrEmpty(savedLink) ? L.T("Sao chép tên bài") : L.T("Sao chép link"),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.78,
            };
            copyBtn.SetResourceReference(Button.ForegroundProperty, "Fg2");
            copyBtn.Click += (_, _) =>
            {
                var toCopy = string.IsNullOrEmpty(savedLink) ? text : savedLink;
                try { Clipboard.SetText(toCopy); ShowToast("\uE8C8", L.T("Đã sao chép link"), text); }
                catch (Exception ex) { Log.Write("liked: copy: " + ex.GetType().Name + ": " + ex.Message); }
            };
            mainRow.Children.Add(copyBtn);

            row.Children.Add(mainRow);
            card.Child = row;
            LikedList.Children.Add(card);
        }
    }
}
