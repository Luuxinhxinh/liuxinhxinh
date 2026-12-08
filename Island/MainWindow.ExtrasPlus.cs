using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// Bookmark tab, Friends tab, upgraded Notes (folders + rich toolbar + images + todos + reminder),
/// and the offline Tools popup (Images → PDF, image convert/compress, ZIP/Unzip, merge text, etc.).
/// </summary>
public partial class MainWindow
{
    // ================================================================ 1. BOOKMARKS

    private string _activeBookmarkFolder = "";

    private void RenderBookmarks()
    {
        if (BookmarkFoldersPanel == null || BookmarkGrid == null) return;

        // Left sidebar: Folders
        BookmarkFoldersPanel.Children.Clear();
        BookmarkFolderCount.Text = L.F("Thư mục {0}", _settings.BookmarkFolders.Count);

        void AddFolderRow(string key, string label, int count)
        {
            bool sel = string.Equals(_activeBookmarkFolder, key, StringComparison.OrdinalIgnoreCase);
            var dp = new DockPanel();
            var cnt = new TextBlock
            {
                Text = count.ToString(),
                FontSize = 11,
                Foreground = (Brush)FindResource("Fg3"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(cnt, Dock.Right);
            dp.Children.Add(cnt);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(key) ? "\uE8A4" : "\uE8B7",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Fg"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
            });
            left.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)FindResource("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 96,
                VerticalAlignment = VerticalAlignment.Center,
            });
            dp.Children.Add(left);

            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 4),
                Cursor = Cursors.Hand,
                Background = sel ? (Brush)FindResource("ChipBg") : Brushes.Transparent,
                BorderBrush = sel ? (Brush)FindResource("TileStroke") : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Child = dp,
            };
            row.MouseLeftButtonUp += (_, _) => { _activeBookmarkFolder = key; RenderBookmarks(); };
            if (!string.IsNullOrEmpty(key))
            {
                row.MouseRightButtonUp += (_, me) =>
                {
                    me.Handled = true;
                    var cm = new ContextMenu { PlacementTarget = row };
                    var del = new MenuItem { Header = L.F("Xóa thư mục \"{0}\"", label) };
                    del.Click += (_, _) =>
                    {
                        _settings.BookmarkFolders.Remove(key);
                        foreach (var b in _settings.Bookmarks.Where(x => x.Folder == key)) b.Folder = "";
                        if (_activeBookmarkFolder == key) _activeBookmarkFolder = "";
                        _settings.Save();
                        RenderBookmarks();
                    };
                    cm.Items.Add(del);
                    cm.IsOpen = true;
                };
            }
            BookmarkFoldersPanel.Children.Add(row);
        }

        AddFolderRow("", L.T("Tất cả bookmark"), _settings.Bookmarks.Count);
        foreach (var f in _settings.BookmarkFolders)
            AddFolderRow(f, f, _settings.Bookmarks.Count(b => string.Equals(b.Folder, f, StringComparison.OrdinalIgnoreCase)));

        // Right area: Header + Grid
        var list = string.IsNullOrEmpty(_activeBookmarkFolder)
            ? _settings.Bookmarks
            : _settings.Bookmarks.Where(b => string.Equals(b.Folder, _activeBookmarkFolder, StringComparison.OrdinalIgnoreCase)).ToList();

        BookmarkHeaderTitle.Text = string.IsNullOrEmpty(_activeBookmarkFolder) ? L.T("Tất cả bookmark") : _activeBookmarkFolder;
        BookmarkHeaderCount.Text = L.F("{0} mục", list.Count);
        BookmarkFooterCount.Text = L.F("Đã lưu {0} mục · Không giới hạn", list.Count);

        BookmarkGrid.Children.Clear();

        // "+ Thêm file" card (matching Ciiboard screenshot)
        var addInner = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        addInner.Children.Add(new TextBlock { Text = "\uE710", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("Fg") });
        addInner.Children.Add(new TextBlock { Text = L.T("Thêm file"), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)FindResource("Fg") });
        addInner.Children.Add(new TextBlock { Text = L.T("hoặc thả vào đây"), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("Fg3") });
        var addCard = new Border
        {
            Width = 148,
            Height = 88,
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("TileBg"),
            BorderBrush = (Brush)FindResource("TileStroke"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            Child = addInner,
        };
        addCard.MouseEnter += (_, _) => addCard.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
        addCard.MouseLeave += (_, _) => addCard.SetResourceReference(Border.BackgroundProperty, "TileBg");
        addCard.MouseLeftButtonUp += (_, _) => BookmarkAddFile_Click(this, new RoutedEventArgs());
        BookmarkGrid.Children.Add(addCard);

        foreach (var bm in list)
        {
            var item = bm;
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var iconGlyph = item.IsUrl ? "\uE774" : Directory.Exists(item.PathOrUrl) ? "\uE8B7" : FileDropActions.IsImage(item.PathOrUrl) ? "\uEB9F" : "\uE8A5";
            body.Children.Add(new TextBlock
            {
                Text = iconGlyph,
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 16,
                Foreground = (Brush)FindResource("Accent"),
                Margin = new Thickness(0, 0, 0, 4),
            });

            var title = new TextBlock
            {
                Text = item.Title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32,
                Foreground = (Brush)FindResource("Fg"),
            };
            Grid.SetRow(title, 1);
            body.Children.Add(title);

            var sub = new TextBlock
            {
                Text = item.IsUrl ? L.T("Link web") : Path.GetExtension(item.PathOrUrl).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext : L.T("Thư mục"),
                FontSize = 10,
                Foreground = (Brush)FindResource("Fg3"),
                Margin = new Thickness(0, 3, 0, 0),
            };
            Grid.SetRow(sub, 2);
            body.Children.Add(sub);

            var card = new Border
            {
                Style = (Style)FindResource("Tile"),
                Width = 148,
                Height = 88,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8, 10, 7),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                ToolTip = item.PathOrUrl + "\n" + L.T("(Bấm để mở · Kéo ra ngoài để thả · Chuột phải để quản lý)"),
                Child = body,
            };
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "TileBg");

            Point? dragStart = null;
            bool dragged = false;
            card.MouseLeftButtonDown += (_, me) => { dragStart = me.GetPosition(card); dragged = false; me.Handled = true; };
            card.MouseMove += (_, me) =>
            {
                if (dragStart == null || me.LeftButton != MouseButtonState.Pressed) return;
                var p = me.GetPosition(card);
                if (Math.Abs(p.X - dragStart.Value.X) > 6 || Math.Abs(p.Y - dragStart.Value.Y) > 6)
                {
                    dragStart = null;
                    dragged = true;
                    var data = new DataObject();
                    if (item.IsUrl) data.SetData(DataFormats.UnicodeText, item.PathOrUrl);
                    else if (File.Exists(item.PathOrUrl) || Directory.Exists(item.PathOrUrl))
                        data.SetData(DataFormats.FileDrop, new[] { item.PathOrUrl });
                    _draggingOut = true;
                    try { DragDrop.DoDragDrop(card, data, DragDropEffects.Copy); } catch { } finally { _draggingOut = false; }
                }
            };
            card.MouseLeftButtonUp += (_, me) =>
            {
                dragStart = null;
                if (dragged) { dragged = false; return; }
                me.Handled = true;
                try { Process.Start(new ProcessStartInfo(item.PathOrUrl) { UseShellExecute = true }); }
                catch (Exception ex) { ShowToast("\uE783", L.T("Không mở được bookmark"), ex.Message); }
            };
            card.MouseRightButtonUp += (_, me) =>
            {
                me.Handled = true;
                var cm = new ContextMenu { PlacementTarget = card };
                if (!item.IsUrl)
                {
                    var reveal = new MenuItem { Header = L.T("Mở thư mục chứa file") };
                    reveal.Click += (_, _) =>
                    {
                        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.PathOrUrl}\"") { UseShellExecute = true }); } catch { }
                    };
                    cm.Items.Add(reveal);
                }
                if (_settings.BookmarkFolders.Count > 0)
                {
                    var move = new MenuItem { Header = L.T("Chuyển vào thư mục") };
                    var mNone = new MenuItem { Header = L.T("(Không thư mục)") };
                    mNone.Click += (_, _) => { item.Folder = ""; _settings.Save(); RenderBookmarks(); };
                    move.Items.Add(mNone);
                    foreach (var fn in _settings.BookmarkFolders)
                    {
                        var f = fn;
                        var mf = new MenuItem { Header = (item.Folder == f ? "✓ " : "") + f };
                        mf.Click += (_, _) => { item.Folder = f; _settings.Save(); RenderBookmarks(); };
                        move.Items.Add(mf);
                    }
                    cm.Items.Add(move);
                }
                var del = new MenuItem { Header = L.T("Gỡ bookmark") };
                del.Click += (_, _) => { _settings.Bookmarks.Remove(item); _settings.Save(); RenderBookmarks(); };
                cm.Items.Add(del);
                cm.IsOpen = true;
            };
            BookmarkGrid.Children.Add(card);
        }

        Remeasure();
    }

    private void BookmarkAddFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn file để ghim vào Bookmark"), Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true)) return;
        AddBookmarkFiles(dlg.FileNames);
    }

    private void AddBookmarkFiles(string[] paths)
    {
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            if (_settings.Bookmarks.Any(b => string.Equals(b.PathOrUrl, p, StringComparison.OrdinalIgnoreCase))) continue;
            _settings.Bookmarks.Insert(0, new BookmarkItem
            {
                Title = Path.GetFileName(p.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : p,
                PathOrUrl = p,
                Folder = _activeBookmarkFolder,
                IsUrl = false,
            });
        }
        _settings.Save();
        RenderBookmarks();
    }

    private void BookmarkAddUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = BookmarkUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(url)) return;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;
        string title = url;
        try { title = new Uri(url).Host.Replace("www.", ""); } catch { }
        _settings.Bookmarks.Insert(0, new BookmarkItem
        {
            Title = title,
            PathOrUrl = url,
            Folder = _activeBookmarkFolder,
            IsUrl = true,
        });
        _settings.Save();
        BookmarkUrlBox.Clear();
        RenderBookmarks();
    }

    private void BookmarkUrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BookmarkAddUrl_Click(sender, e);
    }

    private void BookmarkAddFolder_Click(object sender, RoutedEventArgs e)
    {
        var name = BookmarkNewFolderBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            BookmarkNewFolderRow.Visibility = BookmarkNewFolderRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (BookmarkNewFolderRow.Visibility == Visibility.Visible) BookmarkNewFolderBox.Focus();
            return;
        }
        if (!_settings.BookmarkFolders.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.BookmarkFolders.Add(name);
            _settings.Save();
        }
        BookmarkNewFolderBox.Clear();
        BookmarkNewFolderRow.Visibility = Visibility.Collapsed;
        RenderBookmarks();
    }

    private void BookmarkNewFolderBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BookmarkAddFolder_Click(sender, e);
    }

    private void BookmarkPage_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            e.Handled = true;
            AddBookmarkFiles(files);
        }
    }

    // ================================================================ 2. FRIENDS (2-way LAN Pairing, Live Status & Pet Stickers)

    private FriendPeerService? _friendPeer;
    private FriendEntry? _composeTarget;
    private System.Windows.Threading.DispatcherTimer? _friendBannerTimer;

    internal void InitFriendsPeer()
    {
        bool changed = false;
        if (string.IsNullOrWhiteSpace(_settings.FriendDeviceId))
        {
            _settings.FriendDeviceId = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(_settings.FriendCode))
        {
            _settings.FriendCode = GenerateFriendCode();
            changed = true;
        }
        if (changed) _settings.Save();
        if (_friendPeer != null) return;

        _friendPeer = new FriendPeerService(() =>
        {
            string name = string.IsNullOrWhiteSpace(_settings.FriendNickname)
                ? Environment.UserName
                : _settings.FriendNickname;
            string pet = _settings.Character == "none" ? "owl" : _settings.Character;
            string act = (_lastMedia?.IsPlaying == true && !string.IsNullOrWhiteSpace(_lastMedia.Title))
                ? $"♫ {_lastMedia.Title}"
                : "Đang hoạt động";
            string lanUrl = _lanShare.Running ? _lanShare.Url : "";
            return (_settings.FriendDeviceId, _settings.FriendCode, name, pet, act, lanUrl);
        });

        _friendPeer.PresenceChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (_mode == Mode.Expanded && TabFriends.IsChecked == true)
                RenderFriends();
            _ = FlushPendingFriendFilesAsync();
        });

        _friendPeer.PairCompleted += (peer, autoAdded) => Dispatcher.BeginInvoke(() =>
        {
            RenderFriends();
            _ = FlushPendingFriendFilesAsync();
            if (autoAdded)
            {
                Character.Emote(Emotion.Love);
                MenuBuddy.Emote(Emotion.Love);
                ShowToast("\uE716", L.T("Đã kết bạn 2 chiều!"), L.F("{0} vừa kết nối với bạn", peer.Name), ms: 3800);
            }
        });

        _friendPeer.StickerReceived += (fromName, fromPet, petModelJson, petImageB64, emoTag, label) => Dispatcher.BeginInvoke(() =>
        {
            var emo = emoTag switch
            {
                "Love" => Emotion.Love,
                "Laugh" => Emotion.Laugh,
                "Sad" => Emotion.Sad,
                "Angry" => Emotion.Angry,
                "Surprised" => Emotion.Surprised,
                "Cool" => Emotion.Cool,
                "Dizzy" => Emotion.Dizzy,
                _ => Emotion.Love,
            };
            Character.Emote(emo);
            MenuBuddy.Emote(emo);
            PetOrbChar.Emote(emo);
            var (customModel, customBmp) = CustomPetStore.ImportCompactSnapshot(petModelJson, petImageB64);
            ShowFriendReactionNotice(fromName, string.IsNullOrWhiteSpace(fromPet) ? "owl" : fromPet, customModel, customBmp, emo, label);
        });

        _friendPeer.MessageReceived += (devId, code, fromName, text) => Dispatcher.BeginInvoke(() =>
        {
            Character.Cheer();
            MenuBuddy.Cheer();
            var fr = FindLocalFriend(devId, code, fromName);
            if (fr != null) AppendFriendChat(fr, new FriendChatItem { FromMe = false, SenderName = fromName, Kind = "text", Text = text, Time = DateTime.Now });
            ShowToast("\uE8BD", L.F("Tin nhắn từ {0}", fromName), text, ms: 4800);
        });

        _friendPeer.FileReceived += (devId, code, fromName, fileName, savedPath) => Dispatcher.BeginInvoke(() =>
        {
            Character.Cheer();
            MenuBuddy.Cheer();
            var fr = FindLocalFriend(devId, code, fromName);
            string kind = IsImageFile(savedPath) ? "image" : "file";
            if (fr != null) AppendFriendChat(fr, new FriendChatItem { FromMe = false, SenderName = fromName, Kind = kind, Text = fileName, FilePath = savedPath, Time = DateTime.Now });
            ShowToast("\uE896", L.F("{0} gửi {1}", fromName, kind == "image" ? L.T("ảnh") : L.T("file")), fileName, () =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{savedPath}\"") { UseShellExecute = true }); } catch { }
            }, ms: 5500, keep: true);
        });

        _friendPeer.Start();
    }

    private void ShowFriendReactionNotice(string fromName, string fromPet, CustomPetModel? customModel, System.Windows.Media.Imaging.BitmapSource? customBmp, Emotion emo, string label)
    {
        if (_mode == Mode.Claude || _hidden) return;
        string title = L.F("{0} thả {1}", fromName, label);
        string sub = L.T("Pet của bạn vừa ghé thăm đảo!");

        if (_mode == Mode.Expanded && FriendReactionBanner != null)
        {
            FriendBannerPet.PreviewCustomModel = customModel;
            FriendBannerPet.PreviewCustomBitmap = customBmp;
            FriendBannerPet.Kind = fromPet;
            FriendBannerPet.Emote(emo);
            FriendBannerPet.Tick(0.05);
            FriendBannerTitle.Text = title;
            FriendBannerSub.Text = sub;
            FriendReactionBanner.Visibility = Visibility.Visible;
            _friendBannerTimer?.Stop();
            _friendBannerTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            _friendBannerTimer.Tick += (_, _) =>
            {
                _friendBannerTimer?.Stop();
                FriendReactionBanner.Visibility = Visibility.Collapsed;
            };
            _friendBannerTimer.Start();
        }

        if (_mode != Mode.Expanded)
        {
            _toastKept = null;
            ToastBadge.Visibility = Visibility.Collapsed;
            ToastTextStack.Visibility = Visibility.Collapsed;
            ToastView.Margin = new Thickness(0);
            ToastPetWrap.Visibility = Visibility.Visible;
            ToastPet.ScaleFactor = 1.0;
            ToastPet.PreviewCustomModel = customModel;
            ToastPet.PreviewCustomBitmap = customBmp;
            ToastPet.Kind = fromPet;
            ToastPet.Emote(emo);
            ToastPet.Tick(0.05);
            ToastPetScale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(1.22, 1.0, TimeSpan.FromMilliseconds(380))
            {
                EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = 0.45, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
            ToastPetScale.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(1.22, 1.0, TimeSpan.FromMilliseconds(380))
            {
                EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = 0.45, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
            _toastAction = null;
            PulseGlow(Color.FromRgb(0xFF, 0x5C, 0x8A));
            bool already = _mode == Mode.Toast;
            SetMode(Mode.Toast);
            if (already) { MorphTo(TargetSize(Mode.Toast)); Kick(3); Squish(1.04); Dispatcher.InvokeAsync(async () => { await Task.Delay(140); Unsquish(1); }); }
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(4200);
            _toastTimer.Start();
        }
    }

    public void RequestFriendPairFromSettings(string codeOrIp)
    {
        InitFriendsPeer();
        _friendPeer?.RequestPair(codeOrIp);
    }

    private static string GenerateFriendCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var rng = Random.Shared;
        var a = new string(Enumerable.Range(0, 4).Select(_ => chars[rng.Next(chars.Length)]).ToArray());
        var b = new string(Enumerable.Range(0, 4).Select(_ => chars[rng.Next(chars.Length)]).ToArray());
        return $"{a}-{b}";
    }

    private void RenderFriends()
    {
        if (FriendMyCodeText == null) return;
        InitFriendsPeer();
        RenderFriendEmotions();
        FriendMyCodeText.Text = _settings.FriendCode;

        string selfName = string.IsNullOrWhiteSpace(_settings.FriendNickname) ? Environment.UserName : _settings.FriendNickname;
        string selfAct = (_lastMedia?.IsPlaying == true && !string.IsNullOrWhiteSpace(_lastMedia.Title))
            ? $"♫ {_lastMedia.Title}"
            : L.T("Đang hoạt động");
        if (FriendSelfStatusText != null)
            FriendSelfStatusText.Text = $"🟢 {selfName} · {selfAct}";

        int onlineCount = _settings.Friends.Count(fr => _friendPeer?.GetPresence(fr)?.IsOnline == true);
        FriendCountText.Text = _settings.Friends.Count > 0
            ? L.F("{0} online · {1}/20 bạn", onlineCount, _settings.Friends.Count)
            : L.F("{0} / 20 bạn", 0);

        FriendsListPanel.Children.Clear();
        if (_settings.Friends.Count == 0)
        {
            FriendsListPanel.Children.Add(new TextBlock
            {
                Text = L.T("Chưa có bạn nào. Chỉ cần 1 bên nhập mã (hoặc IP LAN) là cả 2 bên tự hiện nhau!"),
                Style = (Style)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 20, 8, 12),
            });
        }
        else
        {
            foreach (var fr in _settings.Friends.ToList())
            {
                var friend = fr;
                var peer = _friendPeer?.GetPresence(friend);
                bool online = peer?.IsOnline == true;
                string displayName = !string.IsNullOrWhiteSpace(peer?.Name) ? peer.Name : friend.Name;
                string statusLine = online
                    ? (!string.IsNullOrWhiteSpace(peer?.Activity) ? peer.Activity : L.T("Đang trực tuyến"))
                    : L.F("Ngoại tuyến · {0}", friend.Code);

                var row = new DockPanel();
                var del = new Button
                {
                    Style = (Style)FindResource("IconButton"),
                    Content = "\uE711",
                    Width = 24,
                    Height = 24,
                    FontSize = 10,
                    ToolTip = L.T("Xóa bạn"),
                };
                del.Click += (_, _) => { _settings.Friends.Remove(friend); _settings.Save(); RenderFriends(); };
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);

                var sendBtn = new Button
                {
                    Style = (Style)FindResource("GhostPill"),
                    Content = L.T("Gửi file"),
                    FontSize = 10.5,
                    Padding = new Thickness(9, 3.5, 9, 3.5),
                    Margin = new Thickness(0, 0, 4, 0),
                };
                sendBtn.Click += async (_, _) => await SendFilesToFriendFromUiAsync(friend, displayName, sendBtn);
                DockPanel.SetDock(sendBtn, Dock.Right);
                row.Children.Add(sendBtn);

                var msgBtn = new Button
                {
                    Style = (Style)FindResource("GhostPill"),
                    Content = L.T("Nhắn"),
                    FontSize = 10.5,
                    Padding = new Thickness(9, 3.5, 9, 3.5),
                    Margin = new Thickness(0, 0, 4, 0),
                };
                msgBtn.Click += (_, _) =>
                {
                    _composeTarget = friend;
                    FriendComposeTitle.Text = L.F("Trò chuyện với {0}", displayName);
                    FriendComposeDot.Fill = new SolidColorBrush(online ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0x6B, 0x72, 0x80));
                    FriendComposeCard.Visibility = Visibility.Visible;
                    RenderFriendChat();
                    FriendComposeBox.Focus();
                    Remeasure();
                };
                DockPanel.SetDock(msgBtn, Dock.Right);
                row.Children.Add(msgBtn);

                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = new SolidColorBrush(online ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0x6B, 0x72, 0x80)),
                };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = displayName,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Fg"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                info.Children.Add(new TextBlock
                {
                    Text = statusLine,
                    FontSize = 10.5,
                    Foreground = online ? new SolidColorBrush(Color.FromRgb(0x8C, 0xE9, 0x9A)) : (Brush)FindResource("Fg3"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                row.Children.Add(info);

                FriendsListPanel.Children.Add(new Border
                {
                    Style = (Style)FindResource("Tile"),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7, 8, 7),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = row,
                });
            }
        }
        Remeasure();
    }

    private void FriendEditName_Click(object sender, RoutedEventArgs e)
    {
        var cur = string.IsNullOrWhiteSpace(_settings.FriendNickname) ? Environment.UserName : _settings.FriendNickname;
        var next = ShowPromptInput(L.T("Tên hiển thị của bạn"), L.T("Bạn bè trên cùng Wi-Fi sẽ thấy tên này kèm trạng thái của bạn:"), cur);
        if (!string.IsNullOrWhiteSpace(next))
        {
            _settings.FriendNickname = next;
            _settings.Save();
            RenderFriends();
        }
    }

    private void FriendCopyCode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var invite = L.F("Kết bạn trên liuxinh! Mã: {0}", _settings.FriendCode) + (!string.IsNullOrEmpty(_lanShare?.Url) ? $" · LAN: {_lanShare.Url}" : "");
            Clipboard.SetText(invite);
            ShowToast("\uE8C8", L.T("Đã sao chép mã kết bạn"), invite);
        }
        catch { }
    }

    private void FriendRegenCode_Click(object sender, RoutedEventArgs e)
    {
        _settings.FriendCode = GenerateFriendCode();
        _settings.Save();
        _friendPeer?.NotifyCodeChanged();
        RenderFriends();
        ShowToast("\uE72C", L.T("Đã đổi mã mới"), L.T("Kết nối bạn bè cũ vẫn được giữ nguyên"), ms: 2600);
    }

    private void FriendComposeClose_Click(object sender, RoutedEventArgs e)
    {
        FriendComposeCard.Visibility = Visibility.Collapsed;
        _composeTarget = null;
        Remeasure();
    }

    private void FriendQuickChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Content is string txt)
        {
            FriendComposeBox.Text = txt;
            SendComposeMessage();
        }
    }

    private void FriendComposeSend_Click(object sender, RoutedEventArgs e) => SendComposeMessage();

    private void FriendComposeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SendComposeMessage();
    }

    private FriendEntry? FindLocalFriend(string deviceId, string code, string name) =>
        _settings.Friends.FirstOrDefault(f => !string.IsNullOrWhiteSpace(deviceId) && string.Equals(f.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        ?? _settings.Friends.FirstOrDefault(f => !string.IsNullOrWhiteSpace(code) && string.Equals(f.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? _settings.Friends.FirstOrDefault(f => !string.IsNullOrWhiteSpace(name) && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    private static bool IsImageFile(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp";
    }

    private void AppendFriendChat(FriendEntry friend, FriendChatItem item)
    {
        friend.ChatHistory ??= [];
        friend.ChatHistory.Add(item);
        if (friend.ChatHistory.Count > 60)
            friend.ChatHistory.RemoveRange(0, friend.ChatHistory.Count - 60);
        _settings.Save();
        if (_composeTarget != null && (_composeTarget == friend || (!string.IsNullOrEmpty(friend.DeviceId) && _composeTarget.DeviceId == friend.DeviceId)) && FriendComposeCard.Visibility == Visibility.Visible)
            RenderFriendChat();
    }

    private void RenderFriendChat()
    {
        if (FriendChatMessages == null || _composeTarget == null) return;
        FriendChatMessages.Children.Clear();
        var history = _composeTarget.ChatHistory ?? [];
        if (history.Count == 0)
        {
            FriendChatMessages.Children.Add(new TextBlock
            {
                Text = L.T("Chưa có tin nhắn nào. Nhắn hoặc gửi ảnh/file trực tiếp ở dưới!"),
                Style = (Style)FindResource("Muted"),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 10),
            });
            return;
        }

        foreach (var msg in history.TakeLast(40))
        {
            bool me = msg.FromMe;
            var bubble = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(me ? 48 : 0, 0, me ? 0 : 48, 5),
                HorizontalAlignment = me ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = me ? new SolidColorBrush(Color.FromArgb(75, 0x3B, 0x82, 0xF6)) : (Brush)FindResource("TileBg"),
                BorderBrush = me ? new SolidColorBrush(Color.FromArgb(110, 0x60, 0xA5, 0xFA)) : (Brush)FindResource("TileStroke"),
                BorderThickness = new Thickness(1),
            };

            var body = new StackPanel();
            if (msg.Kind == "image" && !string.IsNullOrEmpty(msg.FilePath) && System.IO.File.Exists(msg.FilePath))
            {
                try
                {
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri(msg.FilePath);
                    bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 180;
                    bi.EndInit();
                    bi.Freeze();
                    var img = new Image
                    {
                        Source = bi,
                        MaxWidth = 170,
                        MaxHeight = 110,
                        Stretch = Stretch.Uniform,
                        Cursor = Cursors.Hand,
                        ToolTip = msg.Text + "\n" + L.T("Bấm để mở ảnh"),
                    };
                    var capPath = msg.FilePath;
                    img.MouseLeftButtonUp += (_, _) => { try { Process.Start(new ProcessStartInfo(capPath) { UseShellExecute = true }); } catch { } };
                    body.Children.Add(img);
                }
                catch { }
                body.Children.Add(new TextBlock { Text = msg.Text, FontSize = 10, Foreground = (Brush)FindResource("Fg2"), Margin = new Thickness(0, 3, 0, 0) });
            }
            else if (msg.Kind == "file" && !string.IsNullOrEmpty(msg.FilePath))
            {
                var fileRow = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand };
                fileRow.Children.Add(new TextBlock { Text = "\uE8A5", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)) });
                fileRow.Children.Add(new TextBlock { Text = msg.Text, FontSize = 11.5, FontWeight = FontWeights.Medium, TextDecorations = TextDecorations.Underline, Foreground = (Brush)FindResource("Fg"), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis });
                var capPath = msg.FilePath;
                fileRow.MouseLeftButtonUp += (_, _) =>
                {
                    try
                    {
                        if (System.IO.File.Exists(capPath)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{capPath}\"") { UseShellExecute = true });
                    }
                    catch { }
                };
                body.Children.Add(fileRow);
            }
            else
            {
                body.Children.Add(new TextBlock { Text = msg.Text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Fg") });
            }

            if (msg.Pending) bubble.Opacity = 0.85;

            body.Children.Add(new TextBlock
            {
                Text = msg.Pending ? msg.Time.ToString("HH:mm") + " · " + L.T("Chờ online...") : msg.Time.ToString("HH:mm"),
                FontSize = 9,
                Foreground = msg.Pending ? new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)) : (Brush)FindResource("Fg3"),
                HorizontalAlignment = me ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0),
            });

            bubble.Child = body;
            FriendChatMessages.Children.Add(bubble);
        }
        FriendChatScroll?.ScrollToEnd();
    }

    private async Task SendFilesToFriendFromUiAsync(FriendEntry friend, string displayName, Button? btn = null)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.F("Gửi file trực tiếp tới {0}", displayName),
            Multiselect = true,
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;
        if (btn != null) btn.IsEnabled = false;
        int sentCount = 0;
        int queuedCount = 0;
        string selfName = string.IsNullOrWhiteSpace(_settings.FriendNickname) ? Environment.UserName : _settings.FriendNickname;
        bool isOnline = _friendPeer?.GetPresence(friend)?.IsOnline == true;

        foreach (var fp in dlg.FileNames)
        {
            bool sentNow = false;
            if (_friendPeer != null && isOnline)
            {
                var (ok, _) = await _friendPeer.SendFileToFriendAsync(friend, fp);
                sentNow = ok;
            }

            AppendFriendChat(friend, new FriendChatItem
            {
                FromMe = true,
                SenderName = selfName,
                Kind = IsImageFile(fp) ? "image" : "file",
                Text = System.IO.Path.GetFileName(fp),
                FilePath = fp,
                Pending = !sentNow,
                Time = DateTime.Now,
            });
            if (sentNow) sentCount++;
            else queuedCount++;
        }
        if (btn != null) btn.IsEnabled = true;
        if (sentCount + queuedCount > 0)
        {
            _composeTarget = friend;
            FriendComposeTitle.Text = L.F("Trò chuyện với {0}", displayName);
            FriendComposeCard.Visibility = Visibility.Visible;
            RenderFriendChat();
            Remeasure();
            if (sentCount > 0 && queuedCount == 0)
                ShowToast("\uE898", L.F("Đã gửi {0} file tới {1}", sentCount, displayName), System.IO.Path.GetFileName(dlg.FileNames[0]), ms: 3200);
            else if (queuedCount > 0 && sentCount == 0)
                ShowToast("\uE823", L.F("Đã thêm {0} file vào hàng chờ", queuedCount), L.F("Sẽ tự động gửi khi {0} online", displayName), ms: 3500);
            else
                ShowToast("\uE898", L.F("Đã gửi {0}, chờ {1} file tới {2}", sentCount, queuedCount, displayName), L.T("File còn lại sẽ tự gửi khi online"), ms: 3500);
        }
    }

    private bool _flushingPendingFiles;

    private async Task FlushPendingFriendFilesAsync()
    {
        if (_flushingPendingFiles || _friendPeer == null) return;
        _flushingPendingFiles = true;
        try
        {
            int delivered = 0;
            string lastFile = "";
            string lastFriend = "";
            bool changed = false;

            foreach (var friend in _settings.Friends.ToList())
            {
                if (_friendPeer.GetPresence(friend)?.IsOnline != true) continue;
                var pendingItems = (friend.ChatHistory ?? []).Where(m => m.FromMe && m.Pending && !string.IsNullOrEmpty(m.FilePath)).ToList();
                if (pendingItems.Count == 0) continue;

                foreach (var item in pendingItems)
                {
                    if (!System.IO.File.Exists(item.FilePath))
                    {
                        item.Pending = false;
                        item.Text += " (" + L.T("file không còn tồn tại") + ")";
                        changed = true;
                        continue;
                    }

                    var (ok, _) = await _friendPeer.SendFileToFriendAsync(friend, item.FilePath);
                    if (!ok) break; // peer disconnected or blocked, stop trying this friend for now

                    item.Pending = false;
                    item.Time = DateTime.Now;
                    delivered++;
                    lastFile = item.Text;
                    lastFriend = friend.Name;
                    changed = true;
                }
            }

            if (changed)
            {
                _settings.Save();
                if (_mode == Mode.Expanded && TabFriends.IsChecked == true && _composeTarget != null)
                    RenderFriendChat();
            }
            if (delivered > 0)
            {
                ShowToast("\uE898", L.F("Đã tự động gửi {0} file tới {1}", delivered, lastFriend), lastFile, ms: 3200);
            }
        }
        finally
        {
            _flushingPendingFiles = false;
        }
    }

    private async void FriendComposeAttach_Click(object sender, RoutedEventArgs e)
    {
        var target = _composeTarget ?? _settings.Friends.FirstOrDefault();
        if (target == null) return;
        await SendFilesToFriendFromUiAsync(target, target.Name, sender as Button);
    }

    private void SendComposeMessage()
    {
        var msg = FriendComposeBox.Text.Trim();
        var target = _composeTarget ?? _settings.Friends.FirstOrDefault();
        if (string.IsNullOrEmpty(msg) || target == null) return;
        _friendPeer?.SendMessageToFriend(target, msg);
        string selfName = string.IsNullOrWhiteSpace(_settings.FriendNickname) ? Environment.UserName : _settings.FriendNickname;
        AppendFriendChat(target, new FriendChatItem { FromMe = true, SenderName = selfName, Kind = "text", Text = msg, Time = DateTime.Now });
        FriendComposeBox.Clear();
        Remeasure();
    }

    private void FriendAdd_Click(object sender, RoutedEventArgs e)
    {
        var input = FriendAddBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return;
        InitFriendsPeer();

        bool isUrl = input.StartsWith("http", StringComparison.OrdinalIgnoreCase) || input.Contains(':');
        if (isUrl)
        {
            if (!_settings.Friends.Any(f => string.Equals(f.LastIp, input, StringComparison.OrdinalIgnoreCase) || string.Equals(f.LanUrl, input, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.Friends.Insert(0, new FriendEntry
                {
                    Code = "LAN",
                    Name = L.F("Máy {0}", input),
                    LanUrl = input.StartsWith("http") ? input : "http://" + input,
                    LastIp = input.Split(':')[0],
                });
                _settings.Save();
            }
        }

        _friendPeer?.RequestPair(input);
        FriendAddBox.Clear();
        RenderFriends();
        Character.Cheer();
        MenuBuddy.Cheer();
        ShowToast("\uE716", L.T("Đã gửi lời mời kết bạn"), L.T("Đang tìm theo tên / mã / IP trong mạng LAN…"), ms: 2600);
    }

    private void FriendAddBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FriendAdd_Click(sender, e);
    }

    private readonly List<(CharacterView Pet, Emotion Emo)> _friendEmotionPets = [];
    private string _renderedEmotionPetKind = "";

    private static readonly (Emotion Emo, string Tag, string Label, string BgHex, string BorderHex, string FgHex)[] FriendEmotionDefs =
    [
        (Emotion.Love,      "Love",      "Thương",    "#24FF5C8A", "#55FF5C8A", "#FFFFB3C9"),
        (Emotion.Laugh,     "Laugh",     "Cười",      "#22FBBF24", "#50FBBF24", "#FFFDE68A"),
        (Emotion.Surprised, "Surprised", "Ngạc nhiên", "#2238BDF8", "#5038BDF8", "#FFBAE6FD"),
        (Emotion.Cool,      "Cool",      "Ngầu",      "#22A855F7", "#50A855F7", "#FFE9D5FF"),
        (Emotion.Sad,       "Sad",       "Buồn",      "#2260A5FA", "#5060A5FA", "#FFBFDBFE"),
        (Emotion.Angry,     "Angry",     "Dỗi",       "#22F97316", "#50F97316", "#FFFED7AA"),
        (Emotion.Dizzy,     "Dizzy",     "Chóng mặt", "#22EC4899", "#50EC4899", "#FFFBCFE8"),
    ];

    private void RenderFriendEmotions()
    {
        if (FriendEmotionBar == null) return;
        string petKind = _settings.Character == "none" ? "owl" : _settings.Character;
        if (_renderedEmotionPetKind == petKind && _friendEmotionPets.Count == FriendEmotionDefs.Length) return;
        _renderedEmotionPetKind = petKind;

        FriendEmotionBar.Children.Clear();
        _friendEmotionPets.Clear();
        foreach (var def in FriendEmotionDefs)
        {
            var petView = new CharacterView
            {
                Kind = petKind,
                Width = 28,
                Height = 20,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            petView.Emote(def.Emo);
            petView.Tick(0.25);
            _friendEmotionPets.Add((petView, def.Emo));

            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(petView);
            sp.Children.Add(new TextBlock
            {
                Text = L.T(def.Label),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(def.FgHex)),
            });

            var btn = new Button
            {
                Style = (Style)FindResource("GhostPill"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(def.BgHex)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(def.BorderHex)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3.5, 10, 3.5),
                Margin = new Thickness(0, 0, 5, 5),
                Tag = def.Tag,
                Content = sp,
            };
            var capturedDef = def;
            btn.Click += (_, _) =>
            {
                Character.Emote(capturedDef.Emo);
                MenuBuddy.Emote(capturedDef.Emo);
                PetOrbChar.Emote(capturedDef.Emo);
                _friendPeer?.SendStickerToFriends(_settings.Friends, capturedDef.Tag, L.T(capturedDef.Label));
                ShowToast("\uEB52", L.F("Đã gửi cảm xúc «{0}»", L.T(capturedDef.Label)), L.T("Pet của bạn vừa gửi biểu cảm qua đảo bạn!"));
            };
            FriendEmotionBar.Children.Add(btn);
        }
    }

    private void StepFriendEmotionBar(double dt)
    {
        if (_gazeTicks % 3 != 0) return;
        for (int i = 0; i < _friendEmotionPets.Count; i++)
        {
            var (pv, emo) = _friendEmotionPets[i];
            if (pv.Kind != (_settings.Character == "none" ? "owl" : _settings.Character))
            {
                RenderFriendEmotions();
                return;
            }
            pv.Tick(dt * 3);
            if (_gazeTicks % 45 == 0) pv.Emote(emo);
        }
    }

    private void FriendSticker_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag) return;
        var emo = tag switch
        {
            "Love" => Emotion.Love,
            "Laugh" => Emotion.Laugh,
            "Sad" => Emotion.Sad,
            "Angry" => Emotion.Angry,
            "Surprised" => Emotion.Surprised,
            "Cool" => Emotion.Cool,
            "Dizzy" => Emotion.Dizzy,
            _ => Emotion.Love,
        };
        Character.Emote(emo);
        MenuBuddy.Emote(emo);
        _friendPeer?.SendStickerToFriends(_settings.Friends, tag, b.Content?.ToString() ?? tag);
        ShowToast("\uE76E", L.F("Đã gửi sticker «{0}»", b.Content), L.T("Thú cưng của bạn vừa biểu cảm!"));
    }

    // ================================================================ 3. UPGRADED NOTES (Grid + Rich Editor + Images + Todos + Reminder)

    private string _activeNoteFolder = "";
    private Note? _editingNote;
    private bool _editingIsNew;
    private readonly List<string> _draftImages = [];
    private readonly List<NoteTodo> _draftTodos = [];

    private void RenderNotesUpgraded()
    {
        if (NotesFoldersPanel == null || NotesGrid == null) return;
        NotesEditorView.Visibility = Visibility.Collapsed;
        NotesGridView.Visibility = Visibility.Visible;

        if (!_settings.NoteFolders.Contains("Chung")) _settings.NoteFolders.Insert(0, "Chung");

        NotesFoldersPanel.Children.Clear();
        void AddNoteFolder(string key, string label, int count)
        {
            bool sel = string.Equals(_activeNoteFolder, key, StringComparison.OrdinalIgnoreCase);
            var dp = new DockPanel();
            var cnt = new TextBlock { Text = count.ToString(), FontSize = 11, Foreground = (Brush)FindResource("Fg3"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(cnt, Dock.Right);
            dp.Children.Add(cnt);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(key) ? "\uE8A9" : "\uE8B7",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 12,
                Foreground = (Brush)FindResource("Fg"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
            });
            left.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)FindResource("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 96,
            });
            dp.Children.Add(left);

            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 4),
                Cursor = Cursors.Hand,
                Background = sel ? (Brush)FindResource("ChipBg") : Brushes.Transparent,
                BorderBrush = sel ? (Brush)FindResource("TileStroke") : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Child = dp,
            };
            row.MouseLeftButtonUp += (_, _) => { _activeNoteFolder = key; RenderNotesUpgraded(); };
            NotesFoldersPanel.Children.Add(row);
        }

        AddNoteFolder("", L.T("Tất cả ghi chú"), NotesStore.Notes.Count);
        foreach (var f in _settings.NoteFolders)
            AddNoteFolder(f, f == "Chung" ? L.T("Chung") : f, NotesStore.Notes.Count(n => string.Equals(n.Folder, f, StringComparison.OrdinalIgnoreCase)));

        var list = string.IsNullOrEmpty(_activeNoteFolder)
            ? NotesStore.Notes
            : NotesStore.Notes.Where(n => string.Equals(n.Folder, _activeNoteFolder, StringComparison.OrdinalIgnoreCase)).ToList();

        NotesFooterCount.Text = L.F("Tổng {0} ghi chú · Lưu cục bộ không giới hạn", NotesStore.Notes.Count);
        NotesGrid.Children.Clear();

        // "+ Ghi chú mới" card (matching Ciiboard screenshot)
        var newCard = new Border
        {
            Width = 148,
            Height = 104,
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("TileBg"),
            BorderBrush = (Brush)FindResource("TileStroke"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            Child = new TextBlock
            {
                Text = L.T("+ Ghi chú mới"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Fg"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        newCard.MouseEnter += (_, _) => newCard.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
        newCard.MouseLeave += (_, _) => newCard.SetResourceReference(Border.BackgroundProperty, "TileBg");
        newCard.MouseLeftButtonUp += (_, _) => OpenNoteEditor(null);
        NotesGrid.Children.Add(newCard);

        foreach (var n in list)
        {
            var note = n;
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var titleStr = string.IsNullOrWhiteSpace(note.Title)
                ? (note.Text.Split('\n').FirstOrDefault()?.Trim() ?? L.T("Ghi chú"))
                : note.Title;
            body.Children.Add(new TextBlock
            {
                Text = titleStr,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource("Fg"),
            });

            var snippet = new TextBlock
            {
                Text = note.Text,
                FontSize = 11,
                Foreground = (Brush)FindResource("Fg2"),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 36,
                Margin = new Thickness(0, 4, 0, 0),
            };
            Grid.SetRow(snippet, 1);
            body.Children.Add(snippet);

            var folderLabel = string.IsNullOrEmpty(note.Folder) || note.Folder == "Chung" ? L.T("Chung") : note.Folder;
            var badges = new List<string> { folderLabel };
            if (note.Images.Count > 0) badges.Add(L.F("{0} ảnh", note.Images.Count));
            if (note.Todos.Count > 0) badges.Add(L.F("{0}/{1} việc", note.Todos.Count(t => t.Done), note.Todos.Count));
            var meta = new TextBlock
            {
                Text = string.Join(" · ", badges),
                FontSize = 10,
                Foreground = (Brush)FindResource("Fg3"),
                Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetRow(meta, 2);
            body.Children.Add(meta);

            var card = new Border
            {
                Style = (Style)FindResource("Tile"),
                Width = 148,
                Height = 104,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(11, 9, 11, 8),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                Child = body,
            };
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "TileBg");
            card.MouseLeftButtonUp += (_, _) => OpenNoteEditor(note);
            NotesGrid.Children.Add(card);
        }

        Remeasure();
    }

    private void NoteAddFolder_Click(object sender, RoutedEventArgs e)
    {
        var name = NoteNewFolderBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            NoteNewFolderRow.Visibility = NoteNewFolderRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (NoteNewFolderRow.Visibility == Visibility.Visible) NoteNewFolderBox.Focus();
            return;
        }
        if (!_settings.NoteFolders.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.NoteFolders.Add(name);
            _settings.Save();
        }
        NoteNewFolderBox.Clear();
        NoteNewFolderRow.Visibility = Visibility.Collapsed;
        RenderNotesUpgraded();
    }

    private void NoteNewFolderBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) NoteAddFolder_Click(sender, e);
    }

    private void OpenNoteEditor(Note? note)
    {
        _editingIsNew = note == null;
        _editingNote = note ?? new Note { Folder = string.IsNullOrEmpty(_activeNoteFolder) ? "Chung" : _activeNoteFolder };

        NoteEdFolderBox.Items.Clear();
        foreach (var f in _settings.NoteFolders) NoteEdFolderBox.Items.Add(f);
        if (!NoteEdFolderBox.Items.Contains(_editingNote.Folder)) NoteEdFolderBox.Items.Add(_editingNote.Folder);
        NoteEdFolderBox.SelectedItem = _editingNote.Folder;

        NoteEdTitle.Text = _editingNote.Title;
        NoteEdBody.Text = _editingNote.Text;

        _draftImages.Clear();
        _draftImages.AddRange(_editingNote.Images.Where(File.Exists));
        RenderDraftNoteImages();

        _draftTodos.Clear();
        foreach (var td in _editingNote.Todos) _draftTodos.Add(new NoteTodo { Text = td.Text, Done = td.Done });
        RenderDraftNoteTodos();

        NoteEdRemSwitch.IsChecked = _editingNote.ReminderAt != null;
        NoteEdRemTime.Text = _editingNote.ReminderAt?.ToString("HH:mm") ?? "";
        NoteEdRemTime.Visibility = NoteEdRemSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NoteEdDeleteBtn.Visibility = _editingIsNew ? Visibility.Collapsed : Visibility.Visible;

        NotesGridView.Visibility = Visibility.Collapsed;
        NotesEditorView.Visibility = Visibility.Visible;
        Remeasure();
        Dispatcher.BeginInvoke(() => NoteEdTitle.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void RenderDraftNoteImages()
    {
        NoteEdImagesWrap.Children.Clear();
        foreach (var path in _draftImages.ToList())
        {
            var imgPath = path;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 160;
                bmp.UriSource = new Uri(imgPath);
                bmp.EndInit();
                bmp.Freeze();

                var thumb = new Border
                {
                    Width = 72,
                    Height = 54,
                    CornerRadius = new CornerRadius(8),
                    ClipToBounds = true,
                    Margin = new Thickness(0, 0, 6, 6),
                    Cursor = Cursors.Hand,
                    ToolTip = L.T("Bấm để mở ảnh · Chuột phải để gỡ"),
                    Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill },
                };
                thumb.MouseLeftButtonUp += (_, _) => { try { Process.Start(new ProcessStartInfo(imgPath) { UseShellExecute = true }); } catch { } };
                thumb.MouseRightButtonUp += (_, me) =>
                {
                    me.Handled = true;
                    _draftImages.Remove(imgPath);
                    RenderDraftNoteImages();
                };
                NoteEdImagesWrap.Children.Add(thumb);
            }
            catch { }
        }
        Remeasure();
    }

    private void RenderDraftNoteTodos()
    {
        NoteEdTodosPanel.Children.Clear();
        foreach (var td in _draftTodos.ToList())
        {
            var item = td;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var del = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE711", Width = 24, Height = 24, FontSize = 10 };
            del.Click += (_, _) => { _draftTodos.Remove(item); RenderDraftNoteTodos(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var cb = new CheckBox
            {
                IsChecked = item.Done,
                Foreground = (Brush)FindResource("Fg"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new TextBlock
                {
                    Text = item.Text,
                    TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
                    Opacity = item.Done ? 0.6 : 1,
                },
            };
            cb.Click += (_, _) => { item.Done = cb.IsChecked == true; RenderDraftNoteTodos(); };
            row.Children.Add(cb);
            NoteEdTodosPanel.Children.Add(row);
        }
        Remeasure();
    }

    private void NoteFmt_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string fmt) return;
        int start = NoteEdBody.SelectionStart;
        int len = NoteEdBody.SelectionLength;
        string sel = len > 0 ? NoteEdBody.SelectedText : "";
        string insert = fmt switch
        {
            "B" => $"**{sel}**",
            "I" => $"*{sel}*",
            "U" => $"__{sel}__",
            "S" => $"~~{sel}~~",
            "UL" => $"\n• {sel}",
            "OL" => $"\n1. {sel}",
            _ => sel,
        };
        NoteEdBody.Text = NoteEdBody.Text.Remove(start, len).Insert(start, insert);
        NoteEdBody.CaretIndex = start + insert.Length;
        NoteEdBody.Focus();
    }

    private void NoteEdAddImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn ảnh đính kèm ghi chú"), Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp", Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true)) return;
        foreach (var src in dlg.FileNames)
        {
            try
            {
                var dst = Path.Combine(NotesStore.ImagesDir, $"{Guid.NewGuid():N}{Path.GetExtension(src)}");
                File.Copy(src, dst, true);
                _draftImages.Add(dst);
            }
            catch { }
        }
        RenderDraftNoteImages();
    }

    private void NoteEdPasteImage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img != null)
                {
                    var dst = Path.Combine(NotesStore.ImagesDir, $"{Guid.NewGuid():N}.png");
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(img));
                    using var fs = File.Create(dst);
                    enc.Save(fs);
                    _draftImages.Add(dst);
                    RenderDraftNoteImages();
                    return;
                }
            }
            ShowToast("\uE77F", L.T("Clipboard không có ảnh"), L.T("Hãy chụp ảnh hoặc copy ảnh trước rồi bấm Dán"));
        }
        catch { }
    }

    private void NoteEdAddTodo_Click(object sender, RoutedEventArgs e)
    {
        var t = NoteEdNewTodoBox.Text.Trim();
        if (string.IsNullOrEmpty(t)) return;
        _draftTodos.Add(new NoteTodo { Text = t });
        NoteEdNewTodoBox.Clear();
        RenderDraftNoteTodos();
    }

    private void NoteEdNewTodoBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) NoteEdAddTodo_Click(sender, e);
    }

    private void NoteEdRemSwitch_Click(object sender, RoutedEventArgs e)
    {
        NoteEdRemTime.Visibility = NoteEdRemSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NoteEdRemSwitch.IsChecked == true && string.IsNullOrWhiteSpace(NoteEdRemTime.Text))
            NoteEdRemTime.Text = DateTime.Now.AddMinutes(30).ToString("HH:mm");
    }

    private void NoteEdSave_Click(object sender, RoutedEventArgs e)
    {
        if (_editingNote == null) return;
        var title = NoteEdTitle.Text.Trim();
        var body = NoteEdBody.Text.Trim();
        if (title.Length == 0 && body.Length == 0 && _draftImages.Count == 0 && _draftTodos.Count == 0)
        {
            RenderNotesUpgraded();
            return;
        }
        _editingNote.Title = title;
        _editingNote.Text = body;
        _editingNote.Folder = NoteEdFolderBox.SelectedItem?.ToString() ?? "Chung";
        _editingNote.Images = [.. _draftImages];
        _editingNote.Todos = _draftTodos.Select(t => new NoteTodo { Text = t.Text, Done = t.Done }).ToList();

        if (NoteEdRemSwitch.IsChecked == true)
        {
            var when = CalendarService.ParseWhen(NoteEdRemTime.Text);
            _editingNote.ReminderAt = when;
            if (when != null)
            {
                _settings.Reminders.Add(new Reminder { Title = string.IsNullOrEmpty(title) ? body : title, When = when.Value });
                _settings.Save();
            }
        }
        else _editingNote.ReminderAt = null;

        if (_editingIsNew) NotesStore.Notes.Insert(0, _editingNote);
        NotesStore.Save();
        RenderNotesUpgraded();
    }

    private void NoteEdCancel_Click(object sender, RoutedEventArgs e) => RenderNotesUpgraded();

    private void NoteEdDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingNote != null && !_editingIsNew)
        {
            NotesStore.Notes.Remove(_editingNote);
            NotesStore.Save();
        }
        RenderNotesUpgraded();
    }

    // ================================================================ 4. OFFLINE TOOLS WIDE GRID POPUP & ENGINE (matching Images 6-7)

    private System.Windows.Controls.Primitives.Popup? _toolsGridPopup;

    private void QuickTools_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;
        if (_toolsGridPopup is { IsOpen: true })
        {
            _toolsGridPopup.IsOpen = false;
            return;
        }

        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            VerticalOffset = 8,
            HorizontalOffset = -240,
            AllowsTransparency = true,
            StaysOpen = false,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
        };

        var outer = new Border
        {
            Width = 608,
            Background = new SolidColorBrush(Color.FromRgb(0x11, 0x15, 0x21)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2D, 0x37, 0x52)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 14, 16, 10),
        };
        // Explicit UI font on Popup root so PlacementTarget (IconButton with IconFont) never leaks symbol font to Vietnamese text
        System.Windows.Documents.TextElement.SetFontFamily(outer, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        System.Windows.Documents.TextElement.SetForeground(outer, Brushes.White);

        var root = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 12) };
        var fullBtn = new Button
        {
            Style = (Style)FindResource("Pill"),
            Content = L.T("Mở trang Công cụ đầy đủ →"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 5, 12, 5),
            Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x2A, 0x4A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x5A, 0x9E)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)),
        };
        fullBtn.Click += (_, _) =>
        {
            popup.IsOpen = false;
            OpenSettingsToSection("tools");
        };
        DockPanel.SetDock(fullBtn, Dock.Right);
        hdr.Children.Add(fullBtn);

        var titleSp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleSp.Children.Add(new TextBlock { Text = L.T("CÔNG CỤ NHANH"), Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center });
        titleSp.Children.Add(new TextBlock { Text = L.T(" · Xử lý offline trên máy"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)), VerticalAlignment = VerticalAlignment.Center });
        hdr.Children.Add(titleSp);
        root.Children.Add(hdr);

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        var featuredIds = new[]
        {
            "to-pdf", "img-to-pdf", "pdf-to-img",
            "pdf-to-word", "img-convert", "img-compress",
            "pdf-merge", "pdf-split", "pdf-compress",
            "excel-merge", "word-merge", "ai-doc",
            "qr", "ocr", "picker",
        };
        foreach (var tid in featuredIds)
        {
            var tool = OfficeToolsService.Catalog.FirstOrDefault(t => t.Id == tid);
            if (tool == null) continue;

            var accent = (Color)ColorConverter.ConvertFromString(tool.AccentHex);
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1C, 0x2B)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x27, 0x2F, 0x45)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = Cursors.Hand,
            };

            var row = new DockPanel();
            var badge = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(36, accent.R, accent.G, accent.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(72, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = tool.Icon,
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 14,
                    Foreground = new SolidColorBrush(accent),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = L.T(tool.Title), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = L.T(tool.Subtitle), FontSize = 9.5, Foreground = new SolidColorBrush(Color.FromRgb(0x8D, 0x97, 0xAD)), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            row.Children.Add(sp);
            card.Child = row;

            card.MouseEnter += (_, _) =>
            {
                card.Background = new SolidColorBrush(Color.FromArgb(255, (byte)Math.Min(255, 0x1B + accent.R / 10), (byte)Math.Min(255, 0x21 + accent.G / 10), (byte)Math.Min(255, 0x33 + accent.B / 10)));
                card.BorderBrush = new SolidColorBrush(accent);
            };
            card.MouseLeave += (_, _) =>
            {
                card.Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1C, 0x2B));
                card.BorderBrush = new SolidColorBrush(Color.FromRgb(0x27, 0x2F, 0x45));
            };

            var capturedId = tool.Id;
            card.MouseLeftButtonUp += async (_, _) =>
            {
                popup.IsOpen = false;
                await RunToolFromHubAsync(capturedId, this);
            };
            grid.Children.Add(card);
        }

        root.Children.Add(grid);
        outer.Child = root;
        popup.Child = outer;

        // Keep topmost above island per AGENTS.md invariant
        popup.Opened += (_, _) =>
        {
            _menusOpen++;
            if (PresentationSource.FromVisual(outer) is System.Windows.Interop.HwndSource src)
                Native.KeepTopmost(src.Handle);
        };
        popup.Closed += (_, _) => _menusOpen = Math.Max(0, _menusOpen - 1);

        _toolsGridPopup = popup;
        popup.IsOpen = true;
    }

    internal async Task RunToolFromHubAsync(string toolId, Window? owner = null, string[]? preselected = null, Action? onFinished = null)
    {
        var win = owner ?? this;
        string[]? PickFiles(string title, string filter, bool multi)
        {
            if (preselected is { Length: > 0 }) return preselected;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, Multiselect = multi };
            return ShowModalDialog(() => dlg.ShowDialog(win) == true) && dlg.FileNames.Length > 0 ? dlg.FileNames : null;
        }

        try
        {
            string? outResult = null;
            switch (toolId)
            {
                case "qr": await RunAction("qr"); return;
                case "ocr": await RunAction("ocr"); return;
                case "picker": await RunAction("picker"); return;
                case "cleantext": await RunAction("cleantext"); return;

                case "pdf-view":
                {
                    var files = PickFiles(L.T("Chọn tài liệu cần xem"), "Documents|*.pdf;*.docx;*.pptx;*.xlsx;*.jpg;*.png|All|*.*", false);
                    if (files == null) return;
                    Process.Start(new ProcessStartInfo(files[0]) { UseShellExecute = true });
                    return;
                }

                case "to-pdf":
                {
                    var files = PickFiles(L.T("Chọn file Word / Excel / PowerPoint / Ảnh sang PDF"), "Office & Images|*.docx;*.doc;*.xlsx;*.xls;*.pptx;*.ppt;*.rtf;*.txt;*.jpg;*.jpeg;*.png;*.webp", true);
                    if (files == null) return;
                    ShowToast("\uEA90", L.T("Đang chuyển sang PDF…"), Path.GetFileName(files[0]));
                    foreach (var f in files) outResult = await OfficeToolsService.ConvertOfficeToPdfAsync(f);
                    Done(L.T("Đã chuyển sang PDF"), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "img-to-pdf":
                {
                    var files = PickFiles(L.T("Chọn các ảnh cần gộp thành 1 PDF"), "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp", true);
                    if (files == null) return;
                    var dir = OfficeToolsService.ResolveOutputDir(files[0]);
                    outResult = Path.Combine(dir, $"liuxinh_images_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
                    await Task.Run(() => OfficeToolsService.WriteImagesToPdf(files, outResult));
                    Done(L.T("Đã xuất Ảnh sang PDF"), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "pdf-to-img":
                {
                    var files = PickFiles(L.T("Chọn file PDF cần xuất ra ảnh PNG"), "PDF|*.pdf", false);
                    if (files == null) return;
                    ShowToast("\uE8B9", L.T("Đang xuất từng trang PDF ra ảnh…"), Path.GetFileName(files[0]));
                    foreach (var f in files) outResult = await OfficeToolsService.PdfToImagesAsync(f);
                    Done(L.T("Đã xuất PDF sang ảnh"), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "pdf-to-word":
                {
                    var files = PickFiles(L.T("Chọn file PDF chuyển sang Word / Text"), "PDF|*.pdf", false);
                    if (files == null) return;
                    ShowToast("\uE8A5", L.T("Đang chuyển PDF sang Word…"), Path.GetFileName(files[0]));
                    foreach (var f in files) outResult = await OfficeToolsService.PdfToWordOrTextAsync(f);
                    Done(L.T("Đã xuất tài liệu từ PDF"), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "img-convert":
                {
                    var files = PickFiles(L.T("Chọn ảnh cần đổi định dạng (sang PNG/JPG)"), "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp", true);
                    if (files == null) return;
                    var srcExt = Path.GetExtension(files[0]).ToLowerInvariant();
                    string dstExt = srcExt == ".png" ? "jpg" : "png";
                    await Task.Run(() => { foreach (var f in files) outResult = FileDropActions.ConvertImage(f, dstExt); });
                    Done(L.F("Đã đổi {0} ảnh sang {1}", files.Length, dstExt.ToUpperInvariant()), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "img-compress":
                {
                    var files = PickFiles(L.T("Chọn ảnh cần nén nhẹ"), "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp", true);
                    if (files == null) return;
                    await Task.Run(() => { foreach (var f in files) outResult = FileDropActions.ConvertImage(f, "jpg", 72, 1920); });
                    Done(L.F("Đã nén {0} ảnh", files.Length), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "pdf-merge":
                {
                    var files = PickFiles(L.T("Chọn từ 2 file PDF trở lên để gộp"), "PDF|*.pdf", true);
                    if (files == null) return;
                    ShowToast("\uEA37", L.T("Đang gộp các file PDF…"), L.F("{0} file", files.Length));
                    outResult = await OfficeToolsService.MergePdfsAsync(files);
                    Done(L.F("Đã gộp {0} file PDF", files.Length), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "pdf-split":
                {
                    var files = PickFiles(L.T("Chọn file PDF cần tách từng trang"), "PDF|*.pdf", false);
                    if (files == null) return;
                    ShowToast("\uE8C6", L.T("Đang tách trang PDF…"), Path.GetFileName(files[0]));
                    outResult = await OfficeToolsService.SplitPdfAsync(files[0]);
                    Done(L.T("Đã tách các trang PDF"), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "pdf-compress":
                {
                    var files = PickFiles(L.T("Chọn file PDF cần nén giảm dung lượng"), "PDF|*.pdf", false);
                    if (files == null) return;
                    ShowToast("\uE740", L.T("Đang nén PDF…"), Path.GetFileName(files[0]));
                    foreach (var f in files) outResult = await OfficeToolsService.CompressPdfAsync(f);
                    Done(L.T("Đã nén xong PDF"), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "zip-pack":
                {
                    var files = PickFiles(L.T("Chọn các file cần nén ZIP"), "All|*.*", true);
                    if (files == null) return;
                    outResult = await Task.Run(() => FileDropActions.Zip(files, null));
                    Done(L.T("Đã nén ZIP xong"), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "zip-unpack":
                {
                    var files = PickFiles(L.T("Chọn file ZIP cần giải nén"), "ZIP|*.zip", false);
                    if (files == null) return;
                    foreach (var f in files)
                    {
                        outResult = Path.Combine(OfficeToolsService.ResolveOutputDir(f), Path.GetFileNameWithoutExtension(f));
                        var dst = outResult;
                        await Task.Run(() => ZipFile.ExtractToDirectory(f, dst, overwriteFiles: true));
                    }
                    Done(L.T("Đã giải nén xong"), Path.GetFileName(outResult!), outResult!);
                    break;
                }

                case "excel-merge":
                {
                    var files = PickFiles(L.T("Chọn các file CSV / Excel cần gộp"), "Excel & CSV|*.csv;*.tsv;*.xlsx;*.xls|All|*.*", true);
                    if (files == null) return;
                    outResult = Path.Combine(OfficeToolsService.ResolveOutputDir(files[0]), $"liuxinh_gop_bang_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                    await Task.Run(() =>
                    {
                        var sb = new StringBuilder();
                        for (int i = 0; i < files.Length; i++)
                        {
                            var lines = File.ReadAllLines(files[i], Encoding.UTF8);
                            foreach (var line in (i == 0 ? lines : lines.Skip(1))) sb.AppendLine(line);
                        }
                        File.WriteAllText(outResult, sb.ToString(), new UTF8Encoding(true));
                    });
                    Done(L.F("Đã gộp {0} bảng", files.Length), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "word-merge":
                {
                    var files = PickFiles(L.T("Chọn các file Word / TXT / MD cần gộp"), "Word & Text|*.docx;*.txt;*.md;*.log|All|*.*", true);
                    if (files == null) return;
                    outResult = Path.Combine(OfficeToolsService.ResolveOutputDir(files[0]), $"liuxinh_gop_vanban_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                    var sb = new StringBuilder();
                    foreach (var f in files)
                    {
                        sb.AppendLine($"===== {Path.GetFileName(f)} =====");
                        sb.AppendLine(await OfficeToolsService.ExtractDocumentTextAsync(f, 50000));
                        sb.AppendLine();
                    }
                    await File.WriteAllTextAsync(outResult, sb.ToString(), Encoding.UTF8);
                    Done(L.F("Đã gộp {0} tài liệu", files.Length), Path.GetFileName(outResult), outResult);
                    break;
                }

                case "ai-doc":
                {
                    var files = PickFiles(L.T("Chọn file PDF, PowerPoint (.pptx) hoặc Word (.docx) để AI phân tích"), "Documents|*.pdf;*.pptx;*.docx;*.txt;*.md", false);
                    if (files == null) return;
                    ShowToast("\uE99A", L.T("Đang đọc nội dung tài liệu cho AI…"), Path.GetFileName(files[0]));
                    var extracted = await OfficeToolsService.ExtractDocumentTextAsync(files[0], 14000);
                    var prompt = L.F("Hãy tóm tắt các ý chính và phân tích tài liệu «{0}» sau đây:\n\n{1}", Path.GetFileName(files[0]), extracted);
                    try { Clipboard.SetText(prompt); } catch { }
                    if (owner != null && owner != this) owner.WindowState = WindowState.Minimized;
                    OpenTab(TabAgent);
                    AgentInput.Text = prompt;
                    AgentInput.Focus();
                    ShowToast("\uE99A", L.T("Đã nạp tài liệu vào Agent & Clipboard!"), L.T("Bấm Gửi trong tab Agent hoặc dán (Ctrl+V) vào Antigravity"), ms: 4000);
                    break;
                }
            }

            if (!string.IsNullOrEmpty(outResult))
                OfficeToolsService.RecordRecent(outResult);
            onFinished?.Invoke();
        }
        catch (Exception ex)
        {
            ShowToast("\uE783", L.T("Không xử lý được file"), ex.Message, ms: 3800);
        }
    }

    private async Task ToolImagesToPdfAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Chọn các ảnh cần ghép thành PDF"),
            Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
            Multiselect = true,
        };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true) || dlg.FileNames.Length == 0) return;

        var firstDir = OfficeToolsService.ResolveOutputDir(dlg.FileNames[0]);
        var outPdf = Path.Combine(firstDir, $"liuxinh_images_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        try
        {
            await Task.Run(() => WriteImagesToPdf(dlg.FileNames, outPdf));
            Done(L.T("Đã xuất file PDF"), Path.GetFileName(outPdf), outPdf);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi xuất PDF"), ex.Message); }
    }

    /// <summary>Pure-C# minimal PDF 1.4 writer embedding each image as a JPEG page (0 external dependencies).</summary>
    private static void WriteImagesToPdf(string[] imagePaths, string outPath)
    {
        var pages = new List<(byte[] Jpeg, int W, int H)>();
        foreach (var path in imagePaths)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();

            var enc = new JpegBitmapEncoder { QualityLevel = 88 };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            pages.Add((ms.ToArray(), bmp.PixelWidth, bmp.PixelHeight));
        }

        using var fs = File.Create(outPath);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);
        var offsets = new List<long>();

        void WriteStr(string s) => bw.Write(Encoding.ASCII.GetBytes(s));
        int StartObj() { offsets.Add(fs.Position); int id = offsets.Count; WriteStr($"{id} 0 obj\n"); return id; }

        WriteStr("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        int catalogId = StartObj();
        WriteStr("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        int pagesId = StartObj(); // id = 2
        long pagesPlaceholderPos = fs.Position;
        // Reserve room or compute page object IDs directly: each page uses 3 objects (Image, Content, Page) starting at id 3
        var kids = new StringBuilder();
        for (int i = 0; i < pages.Count; i++) kids.Append($"{3 + i * 3 + 2} 0 R ");
        WriteStr($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        for (int i = 0; i < pages.Count; i++)
        {
            var (jpg, w, h) = pages[i];
            double ptW = Math.Min(595.0, w * 72.0 / 96.0);
            double ptH = ptW * h / Math.Max(1, w);

            int imgObj = StartObj();
            WriteStr($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpg.Length} >>\nstream\n");
            bw.Write(jpg);
            WriteStr("\nendstream\nendobj\n");

            string contentStream = $"q {ptW:0.##} 0 0 {ptH:0.##} 0 0 cm /Im{i} Do Q\n";
            int contObj = StartObj();
            WriteStr($"<< /Length {contentStream.Length} >>\nstream\n{contentStream}endstream\nendobj\n");

            int pageObj = StartObj();
            WriteStr($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {ptW:0.##} {ptH:0.##}] /Resources << /XObject << /Im{i} {imgObj} 0 R >> >> /Contents {contObj} 0 R >>\nendobj\n");
        }

        long xrefPos = fs.Position;
        WriteStr($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets) WriteStr($"{off:D10} 00000 n \n");
        WriteStr($"trailer\n<< /Size {offsets.Count + 1} /Root {catalogId} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }

    private async Task ToolConvertImagesAsync(string ext)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.F("Chọn ảnh chuyển sang {0}", ext.ToUpperInvariant()), Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp", Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true) || dlg.FileNames.Length == 0) return;
        try
        {
            string last = "";
            await Task.Run(() => { foreach (var f in dlg.FileNames) last = FileDropActions.ConvertImage(f, ext); });
            Done(L.F("Đã đổi {0} ảnh sang {1}", dlg.FileNames.Length, ext.ToUpperInvariant()), Path.GetFileName(last), last);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi chuyển ảnh"), ex.Message); }
    }

    private async Task ToolCompressImagesAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn ảnh cần nén nhẹ"), Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp", Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true) || dlg.FileNames.Length == 0) return;
        try
        {
            string last = "";
            await Task.Run(() => { foreach (var f in dlg.FileNames) last = FileDropActions.ConvertImage(f, "jpg", 72, 1920); });
            Done(L.F("Đã nén {0} ảnh", dlg.FileNames.Length), Path.GetFileName(last), last);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi nén ảnh"), ex.Message); }
    }

    private async Task ToolZipFilesAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn các file cần nén ZIP"), Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true) || dlg.FileNames.Length == 0) return;
        try
        {
            var zip = await Task.Run(() => FileDropActions.Zip(dlg.FileNames, null));
            Done(L.T("Đã nén ZIP xong"), Path.GetFileName(zip), zip);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi nén ZIP"), ex.Message); }
    }

    private async Task ToolUnzipFileAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn file ZIP cần giải nén"), Filter = "ZIP|*.zip" };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true)) return;
        try
        {
            var outDir = Path.Combine(Path.GetDirectoryName(dlg.FileName)!, Path.GetFileNameWithoutExtension(dlg.FileName));
            await Task.Run(() => ZipFile.ExtractToDirectory(dlg.FileName, outDir, overwriteFiles: true));
            Done(L.T("Đã giải nén xong"), Path.GetFileName(outDir), outDir);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi giải nén ZIP"), ex.Message); }
    }

    private async Task ToolMergeTextAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Chọn các file văn bản / CSV cần gộp"), Filter = "Text / CSV / MD|*.txt;*.csv;*.md;*.log|All|*.*", Multiselect = true };
        if (!ShowModalDialog(() => dlg.ShowDialog(this) == true) || dlg.FileNames.Length == 0) return;
        try
        {
            var ext = Path.GetExtension(dlg.FileNames[0]);
            if (string.IsNullOrEmpty(ext)) ext = ".txt";
            var outFile = Path.Combine(Path.GetDirectoryName(dlg.FileNames[0])!, $"merged_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
            await Task.Run(() =>
            {
                var sb = new StringBuilder();
                foreach (var f in dlg.FileNames)
                {
                    sb.AppendLine(File.ReadAllText(f, Encoding.UTF8));
                }
                File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8);
            });
            Done(L.F("Đã gộp {0} file", dlg.FileNames.Length), Path.GetFileName(outFile), outFile);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Lỗi gộp file"), ex.Message); }
    }
}
