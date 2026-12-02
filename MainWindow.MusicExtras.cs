using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Music page extras: a wave that moves with the sound, repeat (for players that allow it through
/// Windows media controls) and a heart that keeps the tracks you like in Atoll's own favourites.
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
        RepeatButton.Content = repeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "" : "";
        RepeatButton.Opacity = repeat is Windows.Media.MediaPlaybackAutoRepeatMode.List or Windows.Media.MediaPlaybackAutoRepeatMode.Track ? 1 : 0.45;
        RepeatButton.ToolTip = repeat switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.List => L.T("Повтор: весь список"),
            Windows.Media.MediaPlaybackAutoRepeatMode.Track => L.T("Повтор: этот трек"),
            _ => L.T("Повтор выключен"),
        };

        LikeButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        bool liked = hasTrack && _settings.LikedTracks.Contains(LikeKey(m!));
        LikeButton.Content = liked ? "" : "";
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
        ShowToast(_ownRepeatKey != null ? "" : "", _ownRepeatKey != null ? L.T("Повтор: этот трек") : L.T("Повтор выключен"), _ownRepeatKey);
        RefreshMusicExtras();
    }

    /// <summary>~4 times a second: keep the repeated track playing.</summary>
    private void KeepRepeating()
    {
        AutoAdvancePlaylistIfNeeded();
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
            _settings.LikedTrackPlaylist.Remove(key);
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
            if (!string.IsNullOrEmpty(_settings.ActiveLikedPlaylist) && _settings.ActiveLikedPlaylist != "Tất cả") _settings.LikedTrackPlaylist[key] = _settings.ActiveLikedPlaylist;

            if (_settings.LikedTracks.Count > 500)
            {
                var oldest = _settings.LikedTracks[^1];
                _settings.LikedFrom.Remove(oldest);
                _settings.LikedLinks.Remove(oldest);
                _settings.LikedTrackPlaylist.Remove(oldest);
                _settings.LikedTracks.RemoveAt(_settings.LikedTracks.Count - 1);
            }
            ShowToast("\uEB52", L.T("Đã lưu tên & link yêu thích"), link ?? key, null, new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A)));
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
        LyricsPanel.Opacity = LyricsEmpty.Opacity = show ? 0 : 1;
        if (show) BuildLikedList();
    }

    /// <summary>Liked tracks; a click opens the track in the service it was playing in, or copies "Artist — Title".</summary>
    private List<(string Title, string Url, string Source)> _playlistQueue = [];
    private int _playlistIndex = -1;
    private DateTime _playlistAdvancingAt;
    private bool _groupBySource;
    private bool _addingPlaylist;

    private void AutoAdvancePlaylistIfNeeded()
    {
        if (_playlistQueue.Count == 0 || _playlistIndex < 0 || _musicWeb == null) return;
        if (DateTime.Now - _playlistAdvancingAt < TimeSpan.FromSeconds(4)) return;
        var m = _lastMedia;
        if (m == null || !m.IsPlaying || m.Duration <= TimeSpan.FromSeconds(5)) return;
        if (m.Duration - m.CurrentPosition < TimeSpan.FromSeconds(1.3))
        {
            _playlistAdvancingAt = DateTime.Now;
            _playlistIndex = (_playlistIndex + 1) % _playlistQueue.Count;
            var next = _playlistQueue[_playlistIndex];
            _ = PlayUrlInReusedWebTabAsync(next.Url, next.Source);
            ShowToast("\uE8D6", L.T("Chuyển bài tiếp trong Playlist"), next.Title);
        }
    }

    private void PlayQueueInSingleTab(List<(string Title, string Url, string Source)> queue, bool allowYouTubeBatch)
    {
        if (queue.Count == 0) return;

        // If all items (or a YouTube-only group) are YouTube, merge into 1 watch_videos tab (0 WebView2 RAM)
        var ytUrls = queue.Where(x => x.Source == "YouTube").Select(x => x.Url).ToList();
        if (allowYouTubeBatch && ytUrls.Count == queue.Count)
        {
            var batch = MusicSources.BuildYouTubeBatchUrl(ytUrls);
            if (!string.IsNullOrEmpty(batch) && MusicSources.OpenUrl(batch))
            {
                ShowToast("\uE8D6", L.F("Mở {0} bài YouTube trong 1 tab", ytUrls.Count), batch);
                return;
            }
        }

        // Mixed or non-YouTube: reuse 1 single WebView2 tab so next track replaces the same tab
        _playlistQueue = queue;
        _playlistIndex = 0;
        _playlistAdvancingAt = DateTime.Now;
        var first = _playlistQueue[0];
        _ = PlayUrlInReusedWebTabAsync(first.Url, first.Source);
        ShowToast("\uE8D6", L.F("Đang phát Playlist ({0} bài · 1 tab)", queue.Count), first.Title);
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

    /// <summary>Playlist + saved tracks/links: auto-groups by source and plays without spawning extra tabs.</summary>
    private void BuildLikedList()
    {
        LikedList.Children.Clear();
        if (_settings.LikedPlaylists.Count == 0) _settings.LikedPlaylists = ["Tất cả", "Chill", "Code"];
        if (!_settings.LikedPlaylists.Contains("Tất cả")) _settings.LikedPlaylists.Insert(0, "Tất cả");
        if (string.IsNullOrEmpty(_settings.ActiveLikedPlaylist) || !_settings.LikedPlaylists.Contains(_settings.ActiveLikedPlaylist))
            _settings.ActiveLikedPlaylist = "Tất cả";

        // 1. Playlist chips bar
        var plWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var pl in _settings.LikedPlaylists)
        {
            var capPl = pl;
            bool active = capPl == _settings.ActiveLikedPlaylist;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 4, 4),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = active ? new SolidColorBrush(Color.FromArgb(70, 0x60, 0xA5, 0xFA)) : (Brush)FindResource("TileBg"),
                BorderBrush = active ? new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)) : (Brush)FindResource("TileStroke"),
                Child = new TextBlock
                {
                    Text = capPl == "Tất cả" ? L.T("Tất cả") : capPl,
                    FontSize = 10.5,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = active ? Brushes.White : (Brush)FindResource("Fg2"),
                },
            };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                _settings.ActiveLikedPlaylist = capPl;
                _settings.Save();
                BuildLikedList();
            };
            if (capPl != "Tất cả" && capPl != "Chill" && capPl != "Code")
            {
                chip.ToolTip = L.T("Chuột phải để xóa playlist");
                chip.MouseRightButtonUp += (_, _) =>
                {
                    _settings.LikedPlaylists.Remove(capPl);
                    foreach (var k in _settings.LikedTrackPlaylist.Where(kv => kv.Value == capPl).Select(kv => kv.Key).ToList())
                        _settings.LikedTrackPlaylist.Remove(k);
                    if (_settings.ActiveLikedPlaylist == capPl) _settings.ActiveLikedPlaylist = "Tất cả";
                    _settings.Save();
                    BuildLikedList();
                };
            }
            plWrap.Children.Add(chip);
        }

        var addPlBtn = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 4, 4),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = (Brush)FindResource("TileBg"),
            BorderBrush = (Brush)FindResource("TileStroke"),
            Child = new TextBlock { Text = "+ " + L.T("Playlist"), FontSize = 10.5, Foreground = (Brush)FindResource("Fg2") },
        };
        addPlBtn.MouseLeftButtonUp += (_, _) => { _addingPlaylist = !_addingPlaylist; BuildLikedList(); };
        plWrap.Children.Add(addPlBtn);
        LikedList.Children.Add(plWrap);

        if (_addingPlaylist)
        {
            var addBox = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var tb = new TextBox
            {
                Height = 26,
                FontSize = 11,
                Padding = new Thickness(8, 3, 8, 3),
                Style = (Style)FindResource("SoftBox"),
            };
            void CommitPl()
            {
                var name = tb.Text.Trim();
                if (!string.IsNullOrEmpty(name) && !_settings.LikedPlaylists.Contains(name))
                {
                    _settings.LikedPlaylists.Add(name);
                    _settings.ActiveLikedPlaylist = name;
                    _settings.Save();
                }
                _addingPlaylist = false;
                BuildLikedList();
            }
            var okBtn = new Button
            {
                Content = L.T("Thêm"),
                Style = (Style)FindResource("AccentPill"),
                Padding = new Thickness(10, 3, 10, 3),
                FontSize = 10.5,
                Margin = new Thickness(6, 0, 0, 0),
            };
            okBtn.Click += (_, _) => CommitPl();
            tb.KeyDown += (_, ke) => { if (ke.Key == System.Windows.Input.Key.Enter) CommitPl(); };
            DockPanel.SetDock(okBtn, Dock.Right);
            addBox.Children.Add(okBtn);
            addBox.Children.Add(tb);
            LikedList.Children.Add(addBox);
        }

        // Filter tracks by active playlist
        var items = new List<(string Title, string Url, string Source)>();
        foreach (var t in _settings.LikedTracks.Take(120))
        {
            var pl = _settings.LikedTrackPlaylist.GetValueOrDefault(t);
            if (_settings.ActiveLikedPlaylist != "Tất cả" && !string.Equals(pl, _settings.ActiveLikedPlaylist, StringComparison.OrdinalIgnoreCase))
                continue;
            var source = MusicSources.Named(_settings.LikedFrom.GetValueOrDefault(t));
            var link = _settings.LikedLinks.GetValueOrDefault(t);
            if (string.IsNullOrEmpty(link) && source != null) link = MusicSources.SearchFor(source, t);
            var srcLabel = MusicSources.DetectSourceLabel(link, source?.Name);
            items.Add((t, link ?? "", srcLabel));
        }

        if (items.Count == 0)
        {
            LikedList.Children.Add(new TextBlock
            {
                Text = _settings.LikedTracks.Count == 0
                    ? L.T("Нажмите ♥ под треком, и он появится здесь")
                    : L.T("Playlist này chưa có bài nào — bấm nhãn trên bài để thêm"),
                Style = (Style)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }

        // 2. Smart Play & Group bar
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
        var playAllBtn = new Button
        {
            Content = "▶ " + L.F("Phát Playlist ({0})", items.Count),
            Style = (Style)FindResource("AccentPill"),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 10.5,
            Margin = new Thickness(0, 0, 6, 2),
        };
        var playable = items.Where(x => !string.IsNullOrEmpty(x.Url)).ToList();
        playAllBtn.IsEnabled = playable.Count > 0;
        playAllBtn.Click += (_, _) => PlayQueueInSingleTab(playable, allowYouTubeBatch: true);
        bar.Children.Add(playAllBtn);

        var grpBtn = new Button
        {
            Content = _groupBySource ? L.T("✓ Đang gom theo web") : L.T("Gom theo web"),
            Style = (Style)FindResource("Pill"),
            Padding = new Thickness(9, 4, 9, 4),
            FontSize = 10.5,
            Margin = new Thickness(0, 0, 0, 2),
        };
        grpBtn.Click += (_, _) => { _groupBySource = !_groupBySource; BuildLikedList(); };
        bar.Children.Add(grpBtn);
        LikedList.Children.Add(bar);

        void RenderTrackCard((string Title, string Url, string Source) item)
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
                FontSize = 10,
                Width = 22,
                Height = 22,
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.T("Убрать из избранного"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            delBtn.SetResourceReference(Button.ForegroundProperty, "Fg2");
            delBtn.Click += (_, _) =>
            {
                _settings.LikedTracks.Remove(text);
                _settings.LikedFrom.Remove(text);
                _settings.LikedLinks.Remove(text);
                _settings.LikedTrackPlaylist.Remove(text);
                _settings.Save();
                RefreshMusicExtras();
                BuildLikedList();
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            row.Children.Add(delBtn);

            var copyBtn = new Button
            {
                Content = "\uE8C8",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10,
                Width = 22,
                Height = 22,
                Style = (Style)FindResource("IconButton"),
                ToolTip = string.IsNullOrEmpty(savedLink) ? L.T("Скопировать название") : L.T("Sao chép link"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            copyBtn.SetResourceReference(Button.ForegroundProperty, "Fg2");
            copyBtn.Click += (_, _) =>
            {
                var toCopy = string.IsNullOrEmpty(savedLink) ? text : savedLink;
                try { Clipboard.SetText(toCopy); ShowToast("\uE8C8", L.T("Скопировано"), toCopy); }
                catch (Exception ex) { Log.Write("liked: copy: " + ex.GetType().Name + ": " + ex.Message); }
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            row.Children.Add(copyBtn);

            // Cycle playlist tag on click
            var curPl = _settings.LikedTrackPlaylist.GetValueOrDefault(text);
            var customPls = _settings.LikedPlaylists.Where(p => p != "Tất cả").ToList();
            if (customPls.Count > 0)
            {
                var plTag = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(4, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Background = !string.IsNullOrEmpty(curPl) ? new SolidColorBrush(Color.FromArgb(45, 0x60, 0xA5, 0xFA)) : new SolidColorBrush(Color.FromArgb(20, 0xFF, 0xFF, 0xFF)),
                    ToolTip = L.T("Bấm để đổi Playlist cho bài này"),
                    Child = new TextBlock
                    {
                        Text = string.IsNullOrEmpty(curPl) ? "+" : curPl,
                        FontSize = 9.5,
                        Foreground = !string.IsNullOrEmpty(curPl) ? new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)) : (Brush)FindResource("Fg3"),
                    },
                };
                plTag.MouseLeftButtonUp += (_, _) =>
                {
                    int idxPl = string.IsNullOrEmpty(curPl) ? -1 : customPls.IndexOf(curPl);
                    if (idxPl + 1 < customPls.Count) _settings.LikedTrackPlaylist[text] = customPls[idxPl + 1];
                    else _settings.LikedTrackPlaylist.Remove(text);
                    _settings.Save();
                    BuildLikedList();
                };
                DockPanel.SetDock(plTag, Dock.Right);
                row.Children.Add(plTag);
            }

            var info = new StackPanel { Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent };
            var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
            titleLine.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(38, srcCol.R, srcCol.G, srcCol.B)),
                Child = new TextBlock { Text = item.Source, FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(srcCol) },
            });
            titleLine.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 210,
            });
            info.Children.Add(titleLine);
            info.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrEmpty(savedLink) ? savedLink : L.T("Không có link — bấm để copy tên"),
                FontSize = 9.8,
                Foreground = !string.IsNullOrEmpty(savedLink) ? new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)) : (Brush)FindResource("Fg3"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            });
            info.MouseLeftButtonUp += (_, _) =>
            {
                if (!string.IsNullOrEmpty(savedLink))
                {
                    // If Island's single web tab is already open, navigate right inside it so no extra tab opens!
                    if (_musicWeb?.CoreWebView2 != null && (savedLink.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || savedLink.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                        _ = PlayUrlInReusedWebTabAsync(savedLink, item.Source);
                    else if (MusicSources.OpenUrl(savedLink))
                        ShowToast("\uE8D6", L.T("Đang mở link đã lưu"), text);
                    return;
                }
                try { Clipboard.SetText(text); ShowToast("\uE8C8", L.T("Скопировано"), text); }
                catch (Exception ex) { Log.Write("liked: open: " + ex.GetType().Name + ": " + ex.Message); }
            };
            row.Children.Add(info);

            card.Child = row;
            LikedList.Children.Add(card);
        }

        if (_groupBySource)
        {
            foreach (var grp in items.GroupBy(x => x.Source))
            {
                var gItems = grp.Where(x => !string.IsNullOrEmpty(x.Url)).ToList();
                var hdr = new DockPanel { Margin = new Thickness(2, 4, 2, 4) };
                if (gItems.Count > 0)
                {
                    var gPlay = new Button
                    {
                        Content = grp.Key == "YouTube" && gItems.Count > 1 ? "▶ " + L.T("Gộp 1 tab") : "▶ " + L.T("Phát nhóm"),
                        Style = (Style)FindResource("Pill"),
                        Padding = new Thickness(8, 2, 8, 2),
                        FontSize = 9.5,
                    };
                    gPlay.Click += (_, _) => PlayQueueInSingleTab(gItems, allowYouTubeBatch: true);
                    DockPanel.SetDock(gPlay, Dock.Right);
                    hdr.Children.Add(gPlay);
                }
                hdr.Children.Add(new TextBlock
                {
                    Text = $"{grp.Key} ({grp.Count()})",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(SourceBadgeColor(grp.Key)),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                LikedList.Children.Add(hdr);
                foreach (var it in grp) RenderTrackCard(it);
            }
        }
        else
        {
            foreach (var it in items) RenderTrackCard(it);
        }
    }
}