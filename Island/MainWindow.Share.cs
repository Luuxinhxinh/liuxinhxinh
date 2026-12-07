using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DynamicIsland.Services;
using IOPath = System.IO.Path;

namespace DynamicIsland;

/// <summary>
/// Share tab: device-aware two-way LAN file sharing with file type icons,
/// live web client manager (approve/block/rename/target), and live progress.
/// </summary>
public partial class MainWindow
{
    private readonly LanShareService _lanShare = new();
    private bool _shareInitialized;
    private string _selectedShareDeviceId = ""; // empty = send to all approved devices

    private void InitShareTab()
    {
        bool needStart = false;
        if (!_shareInitialized)
        {
            _shareInitialized = true;
            _lanShare.Changed += () => Dispatcher.BeginInvoke(RenderShareUi);
            _lanShare.TextReceived += entry => Dispatcher.BeginInvoke(() =>
            {
                bool isUrl = Uri.TryCreate(entry.Text, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");
                ShowToast(isUrl ? "\uE71B" : "\uE8BD", L.T("Nhận chữ / link từ điện thoại"), entry.Text, () =>
                {
                    try
                    {
                        Clipboard.SetText(entry.Text);
                        if (isUrl) SafeShell.OpenUrl(entry.Text);
                    }
                    catch { }
                });
            });
            needStart = true;
        }
        RenderShareUi();
        _ = Task.Run(() =>
        {
            if (needStart) _lanShare.Start();
            else if (_lanShare.Running) _lanShare.RefreshIp();
            bool fwOk = LanShareService.IsFirewallRulePresent();
            Dispatcher.BeginInvoke(() =>
            {
                RenderShareUi();
                ShareFirewallButton.Visibility = fwOk ? Visibility.Collapsed : Visibility.Visible;
            });
        });
    }

    private void OpenLanShareWithFiles(string[] files)
    {
        _dropped = [];
        InitShareTab();
        if (!_lanShare.Running) _lanShare.Start();
        _lanShare.AddFiles(files, _selectedShareDeviceId);
        TabShare.IsChecked = true;
        Expand();
    }

    private Border MakeFileTypeBadge(string fileName, double boxSize = 26)
    {
        var (glyph, hex, _, kind) = LanShareService.GetFileTypeVisual(fileName);
        var col = (Color)ColorConverter.ConvertFromString(hex);
        var topCol = Color.FromArgb(245,
            (byte)Math.Min(255, col.R + 28),
            (byte)Math.Min(255, col.G + 28),
            (byte)Math.Min(255, col.B + 28));
        var botCol = Color.FromArgb(235, col.R, col.G, col.B);
        var grad = new LinearGradientBrush(topCol, botCol, 45);
        grad.Freeze();
        return new Border
        {
            Width = boxSize,
            Height = boxSize,
            CornerRadius = new CornerRadius(7),
            Background = grad,
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            BorderThickness = new Thickness(0.8),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = kind,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = boxSize * 0.50,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private void RenderShareUi()
    {
        if (!_shareInitialized) return;

        var devices = _lanShare.Devices;
        if (!string.IsNullOrEmpty(_selectedShareDeviceId) && !devices.Any(d => d.DeviceId == _selectedShareDeviceId))
            _selectedShareDeviceId = "";

        if (_lanShare.Running)
        {
            ShareUrlText.Text = _lanShare.Url;
            ShareToggleButton.Content = L.T("Tắt chia sẻ LAN");
            if (ShareQrImage.Source == null || ShareQrImage.Tag as string != _lanShare.Url)
            {
                ShareQrImage.Source = TextTools.QrCode(_lanShare.Url, 320);
                ShareQrImage.Tag = _lanShare.Url;
            }
            ShareStatusDot.SetResourceReference(Shape.FillProperty,
                _lanShare.PhoneConnected ? "Accent" : "Warm");
            int online = _lanShare.OnlineDeviceCount;
            ShareConnText.Text = online > 0
                ? L.F("{0} thiết bị đang online", online)
                : L.T("Quét QR cùng Wi-Fi");
        }
        else
        {
            ShareUrlText.Text = L.T("Chia sẻ đang tắt");
            ShareToggleButton.Content = L.T("Bật chia sẻ LAN");
            ShareQrImage.Source = null;
            ShareQrImage.Tag = null;
            ShareStatusDot.SetResourceReference(Shape.FillProperty, "Fg3");
            ShareConnText.Text = L.T("Bấm Bật để tạo mã QR");
        }

        ShareApprovalButton.Content = _lanShare.RequireApproval
            ? L.T("🔒 Duyệt người vào: Bật")
            : L.T("🔓 Duyệt người vào: Tắt");
        ShareApprovalButton.SetResourceReference(Button.ForegroundProperty,
            _lanShare.RequireApproval ? "Warm" : "Fg");

        // 0. Devices manager bar
        RenderShareDevicesBar(devices);

        var targetDev = devices.FirstOrDefault(d => d.DeviceId == _selectedShareDeviceId);
        ShareSendHeader.Text = targetDev != null
            ? L.F("Gửi riêng → {0}", targetDev.Name)
            : L.T("Gửi đến: tất cả thiết bị đã duyệt");

        // 1. Outgoing shared texts/links + files (PC <-> Device)
        ShareFilesList.Children.Clear();
        var texts = _lanShare.SharedTexts;
        var files = _lanShare.SharedFiles;
        foreach (var tx in texts)
        {
            var entry = tx;
            bool isUrl = Uri.TryCreate(entry.Text, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");
            var row = new DockPanel { Margin = new Thickness(2, 2, 2, 6) };

            var del = new Button
            {
                Content = "\uE711",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10,
                Width = 24,
                Height = 24,
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.T("Xóa"),
            };
            del.SetResourceReference(Button.ForegroundProperty, "Fg2");
            del.Click += (_, _) => _lanShare.RemoveSharedText(entry.Id);
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var copyBtn = new Button
            {
                Content = "\uE8C8",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10.5,
                Width = 24,
                Height = 24,
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.T("Sao chép link"),
            };
            copyBtn.SetResourceReference(Button.ForegroundProperty, "Fg2");
            copyBtn.Click += (_, _) =>
            {
                try { Clipboard.SetText(entry.Text); ShowToast("\uE8C8", L.T("Đã copy"), entry.Text); } catch { }
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            row.Children.Add(copyBtn);

            if (isUrl)
            {
                var openBtn = new Button
                {
                    Content = "\uE8A7",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 10.5,
                    Width = 24,
                    Height = 24,
                    Style = (Style)FindResource("IconButton"),
                    ToolTip = L.T("Mở link"),
                };
                openBtn.SetResourceReference(Button.ForegroundProperty, "AccentBlue");
                openBtn.Click += (_, _) => SafeShell.OpenUrl(entry.Text);
                DockPanel.SetDock(openBtn, Dock.Right);
                row.Children.Add(openBtn);
            }

            var badgeCol = isUrl ? Color.FromRgb(0x3B, 0x82, 0xF6) : Color.FromRgb(0x34, 0xD3, 0x99);
            var badge = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(38, badgeCol.R, badgeCol.G, badgeCol.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, badgeCol.R, badgeCol.G, badgeCol.B)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isUrl ? "\uE71B" : "\uE8BD",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(badgeCol),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            sp.Children.Add(new TextBlock
            {
                Text = entry.Text,
                FontSize = 11.8,
                FontWeight = FontWeights.Medium,
                Foreground = isUrl ? new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)) : (Brush)FindResource("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{(entry.IsFromPhone ? entry.SenderName : "PC")} · {entry.CreatedAt:HH:mm}",
                FontSize = 10,
                Foreground = (Brush)FindResource("Fg2"),
            });
            sp.MouseLeftButtonUp += (_, _) =>
            {
                try { Clipboard.SetText(entry.Text); ShowToast("\uE8C8", L.T("Đã copy"), entry.Text); } catch { }
            };
            row.Children.Add(sp);
            ShareFilesList.Children.Add(row);
        }

        if (files.Count == 0 && texts.Count == 0)
        {
            ShareFilesList.Children.Add(new TextBlock
            {
                Text = targetDev != null
                    ? L.F("Kéo thả file hoặc bấm «+ Chọn file» để gửi riêng cho {0}", targetDev.Name)
                    : L.T("Kéo thả file vào đây hoặc bấm «+ Chọn file» để chia sẻ"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 22, 8, 8),
                Foreground = (Brush)FindResource("Fg2"),
            });
        }
        else
        {
            foreach (var f in files)
            {
                var row = new DockPanel { Margin = new Thickness(2, 2, 2, 5) };
                var del = new Button
                {
                    Content = "\uE711",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 10,
                    Width = 24,
                    Height = 24,
                    Style = (Style)FindResource("IconButton"),
                    ToolTip = L.T("Gỡ khỏi danh sách gửi"),
                };
                del.SetResourceReference(Button.ForegroundProperty, "Fg2");
                var fid = f.Id;
                del.Click += (_, _) => _lanShare.RemoveSharedFile(fid);
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);

                // Target pill button (click to assign/cycle receiver)
                var targetBadge = new Button
                {
                    Content = string.IsNullOrEmpty(f.TargetDeviceId) ? L.T("Mọi thiết bị") : $"→ {f.TargetDeviceName}",
                    FontSize = 10,
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(4, 0, 4, 0),
                    Style = (Style)FindResource("GhostPill"),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = L.T("Bấm để đổi đối tượng nhận (theo thiết bị đang chọn ở trên)"),
                };
                targetBadge.SetResourceReference(Button.ForegroundProperty,
                    string.IsNullOrEmpty(f.TargetDeviceId) ? "Fg2" : "AccentBlue");
                targetBadge.Click += (_, _) => _lanShare.RetargetFile(fid, _selectedShareDeviceId);
                DockPanel.SetDock(targetBadge, Dock.Right);
                row.Children.Add(targetBadge);

                var badge = MakeFileTypeBadge(f.FileName, 26);
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);

                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock
                {
                    Text = f.FileName,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource("Fg"),
                });
                sp.Children.Add(new TextBlock
                {
                    Text = f.Downloads > 0
                        ? L.F("{0} · Đã tải {1} lần", LanShareService.FormatSize(f.Size), f.Downloads)
                        : LanShareService.FormatSize(f.Size),
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("Fg2"),
                });
                row.Children.Add(sp);
                ShareFilesList.Children.Add(row);
            }
        }

        // 2. Live 2-way transfers with real device names & file icons
        ShareTransfersList.Children.Clear();
        var txs = _lanShare.Transfers;
        if (txs.Count == 0)
        {
            ShareTransfersList.Children.Add(new TextBlock
            {
                Text = L.T("Chưa có file nào đang gửi hoặc nhận"),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 36, 8, 8),
                Foreground = (Brush)FindResource("Fg2"),
            });
        }
        else
        {
            foreach (var tx in txs.Where(t => t.State != "Discarded").Take(12))
            {
                double pct = tx.TotalBytes > 0 ? Math.Clamp(tx.TransferredBytes * 100.0 / tx.TotalBytes, 0, 100) : 100;
                var dirBadge = tx.IsIncoming ? $"{tx.DeviceName} → PC" : $"PC → {tx.DeviceName}";
                var statusText = tx.State switch
                {
                    "Pending" => L.F("Chờ lưu · {0}", LanShareService.FormatSize(tx.TotalBytes)),
                    "Done" => L.F("✓ Đã lưu · {0}", LanShareService.FormatSize(tx.TotalBytes)),
                    "Error" => L.F("✕ Lỗi: {0}", tx.Error),
                    _ => $"{pct:0}% · {LanShareService.FormatSize((long)tx.SpeedBytesPerSec)}/s",
                };

                var card = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 5),
                    Background = (Brush)FindResource("ChipBg"),
                    Cursor = tx.State == "Done" && File.Exists(tx.SavedPath) ? Cursors.Hand : Cursors.Arrow,
                };
                if (tx.State == "Done" && File.Exists(tx.SavedPath))
                {
                    card.ToolTip = L.T("Bấm để mở vị trí file trong Explorer");
                    var path = tx.SavedPath;
                    card.MouseLeftButtonUp += (_, _) =>
                    {
                        try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
                    };
                }

                var stack = new StackPanel();
                var top = new DockPanel();

                if (tx.IsIncoming && tx.State == "Pending")
                {
                    var txId = tx.Id;
                    var discardBtn = new Button
                    {
                        Content = "\uE711",
                        FontFamily = (FontFamily)FindResource("IconFont"),
                        FontSize = 10,
                        Width = 24,
                        Height = 24,
                        Margin = new Thickness(4, 0, 0, 0),
                        Style = (Style)FindResource("IconButton"),
                        ToolTip = L.T("Bỏ qua (không lưu)"),
                    };
                    discardBtn.SetResourceReference(Button.ForegroundProperty, "Danger");
                    discardBtn.Click += (_, _) => _lanShare.DiscardIncoming(txId);
                    DockPanel.SetDock(discardBtn, Dock.Right);
                    top.Children.Add(discardBtn);

                    var saveBtn = new Button
                    {
                        Content = L.T("Lưu"),
                        FontSize = 11,
                        Padding = new Thickness(10, 3, 10, 3),
                        Margin = new Thickness(6, 0, 0, 0),
                        Style = (Style)FindResource("GhostPill"),
                        ToolTip = L.T("Lưu file vào Downloads\\liuxinh"),
                    };
                    saveBtn.SetResourceReference(Button.ForegroundProperty, "Accent");
                    saveBtn.Click += (_, _) =>
                    {
                        var saved = _lanShare.AcceptIncoming(txId);
                        if (saved != null) ShowToast("\uE896", L.T("Đã lưu file"), IOPath.GetFileName(saved), ms: 2500);
                    };
                    DockPanel.SetDock(saveBtn, Dock.Right);
                    top.Children.Add(saveBtn);
                }
                else
                {
                    var st = new TextBlock
                    {
                        Text = statusText,
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = (Brush)FindResource(tx.State == "Error" ? "Danger" : (tx.State == "Done" ? "Accent" : "Fg2")),
                    };
                    DockPanel.SetDock(st, Dock.Right);
                    top.Children.Add(st);
                }

                var txBadge = MakeFileTypeBadge(tx.FileName, 24);
                DockPanel.SetDock(txBadge, Dock.Left);
                top.Children.Add(txBadge);

                var txInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                txInfo.Children.Add(new TextBlock
                {
                    Text = tx.FileName,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource("Fg"),
                });
                txInfo.Children.Add(new TextBlock
                {
                    Text = dirBadge,
                    FontSize = 10,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(tx.IsIncoming ? "AccentBlue" : "Accent"),
                });
                top.Children.Add(txInfo);
                stack.Children.Add(top);

                if (tx.IsIncoming && tx.State == "Pending")
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = statusText,
                        FontSize = 10.5,
                        Margin = new Thickness(32, 2, 0, 0),
                        Foreground = (Brush)FindResource("Warm"),
                    });
                }
                else
                {
                    var barBg = new Border
                    {
                        Height = 4,
                        CornerRadius = new CornerRadius(2),
                        Margin = new Thickness(0, 6, 0, 0),
                        Background = (Brush)FindResource("TrackBg"),
                        ClipToBounds = true,
                    };
                    var barGrid = new Grid();
                    barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, pct), GridUnitType.Star) });
                    barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 100.0 - pct), GridUnitType.Star) });
                    var barFill = new Border
                    {
                        Height = 4,
                        CornerRadius = new CornerRadius(2),
                        Background = (Brush)FindResource(tx.State == "Error" ? "Danger" : (tx.State == "Done" ? "Accent" : (tx.IsIncoming ? "AccentBlue" : "Accent"))),
                    };
                    Grid.SetColumn(barFill, 0);
                    if (pct > 0) barGrid.Children.Add(barFill);
                    barBg.Child = barGrid;
                    stack.Children.Add(barBg);
                }

                card.Child = stack;
                ShareTransfersList.Children.Add(card);
            }
        }
    }

    private void RenderShareDevicesBar(IReadOnlyList<LanClientDevice> devices)
    {
        ShareDevicesList.Children.Clear();
        int pendingCount = devices.Count(d => d.Status == "Pending");
        ShareDevicesSummary.Text = pendingCount > 0
            ? L.F("{0} thiết bị chờ duyệt · {1} tổng", pendingCount, devices.Count)
            : devices.Count > 0
                ? L.F("{0} online / {1} thiết bị", devices.Count(d => d.IsOnline), devices.Count)
                : L.T("Chưa có thiết bị nào truy cập");

        // "All devices" chip
        bool allSel = string.IsNullOrEmpty(_selectedShareDeviceId);
        var allChip = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(0, 0, 6, 0),
            Background = (Brush)FindResource(allSel ? "AccentBlue" : "ChipBg"),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T("Gửi cho tất cả thiết bị đã duyệt"),
            Child = new TextBlock
            {
                Text = L.T("Tất cả"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
            },
        };
        allChip.MouseLeftButtonUp += (_, _) => { _selectedShareDeviceId = ""; RenderShareUi(); };
        ShareDevicesList.Children.Add(allChip);

        foreach (var d in devices)
        {
            var dev = d;
            bool sel = string.Equals(_selectedShareDeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase);
            bool blocked = dev.Status == "Blocked";
            bool pending = dev.Status == "Pending";

            var chip = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 4, 6, 4),
                Margin = new Thickness(0, 0, 6, 0),
                Background = (Brush)FindResource(sel ? "AccentBlue" : "ChipBg"),
                BorderThickness = new Thickness(pending ? 1.2 : 0),
                BorderBrush = pending ? (Brush)FindResource("Warm") : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Opacity = blocked ? 0.55 : 1.0,
                ToolTip = L.F("{0} ({1})\nBấm để gửi riêng cho thiết bị này", dev.Name, dev.RemoteIp),
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = (Brush)FindResource(blocked ? "Danger" : (pending ? "Warm" : (dev.IsOnline ? "Accent" : "Fg3"))),
            });
            row.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(dev.RemoteIp) ? dev.Name : $"{dev.Name} · {dev.RemoteIp}",
                FontSize = 11,
                FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 175,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            // Quick Rename button
            var renameBtn = new Button
            {
                Content = "\uE70F",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 9,
                Width = 18,
                Height = 18,
                Margin = new Thickness(4, 0, 0, 0),
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.T("Đặt lại tên thiết bị"),
            };
            renameBtn.Click += (_, e) =>
            {
                e.Handled = true;
                var next = ShowPromptInput(L.T("Đặt tên thiết bị"), L.F("Đặt tên dễ nhớ cho {0}:", dev.RemoteIp), dev.Name);
                if (!string.IsNullOrWhiteSpace(next)) _lanShare.RenameDevice(dev.DeviceId, next);
            };
            row.Children.Add(renameBtn);

            if (pending || blocked)
            {
                var allowBtn = new Button
                {
                    Content = "\uE73E",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 9.5,
                    Width = 18,
                    Height = 18,
                    Margin = new Thickness(2, 0, 0, 0),
                    Style = (Style)FindResource("IconButton"),
                    ToolTip = L.T("Cho phép truy cập"),
                };
                allowBtn.SetResourceReference(Button.ForegroundProperty, "Accent");
                allowBtn.Click += (_, e) => { e.Handled = true; _lanShare.SetDeviceStatus(dev.DeviceId, "Approved"); };
                row.Children.Add(allowBtn);
            }
            if (!blocked)
            {
                var blockBtn = new Button
                {
                    Content = "\uE711",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 9,
                    Width = 18,
                    Height = 18,
                    Margin = new Thickness(2, 0, 0, 0),
                    Style = (Style)FindResource("IconButton"),
                    ToolTip = L.T("Chặn thiết bị này"),
                };
                blockBtn.SetResourceReference(Button.ForegroundProperty, "Danger");
                blockBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    _lanShare.SetDeviceStatus(dev.DeviceId, "Blocked");
                    if (_selectedShareDeviceId == dev.DeviceId) _selectedShareDeviceId = "";
                };
                row.Children.Add(blockBtn);
            }

            chip.Child = row;
            chip.MouseLeftButtonUp += (_, _) =>
            {
                if (blocked) return;
                _selectedShareDeviceId = dev.DeviceId;
                RenderShareUi();
            };
            ShareDevicesList.Children.Add(chip);
        }
    }

    private void ShareTextInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ShareSendText_Click(sender, e);
    }

    private void ShareSendText_Click(object sender, RoutedEventArgs e)
    {
        var txt = ShareTextInput.Text.Trim();
        if (txt.Length == 0) return;
        if (!_lanShare.Running) _lanShare.Start();
        _lanShare.AddSharedText(txt, _selectedShareDeviceId);
        ShareTextInput.Text = "";
        ShowToast("\uE8BD", L.T("Đã gửi chữ / link"), txt);
    }

    private void SharePasteAndSend_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            var txt = Clipboard.GetText().Trim();
            if (txt.Length == 0) return;
            if (!_lanShare.Running) _lanShare.Start();
            _lanShare.AddSharedText(txt, _selectedShareDeviceId);
            ShowToast("\uE8BD", L.T("Đã gửi chữ / link"), txt);
        }
        catch { }
    }

    private string? ShowPromptInput(string title, string prompt, string initial)
    {
        var w = new Window
        {
            Title = title,
            Width = 340,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x18, 0x24)),
            Foreground = Brushes.White,
            Topmost = true,
        };
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = prompt, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new TextBox
        {
            Text = initial,
            Padding = new Thickness(8, 5, 8, 5),
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x11, 0x1A)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x46, 0x64)),
        };
        tb.SelectAll();
        sp.Children.Add(tb);
        var ok = new Button { Content = L.T("Lưu"), Width = 72, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.DialogResult = true;
        sp.Children.Add(ok);
        w.Content = sp;
        tb.Focus();
        return ShowModalDialog(() => w.ShowDialog() == true) ? tb.Text.Trim() : null;
    }

    private void ShareApprovalToggle_Click(object sender, RoutedEventArgs e)
    {
        _lanShare.SetRequireApproval(!_lanShare.RequireApproval);
        RenderShareUi();
    }

    private void ShareToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_lanShare.Running) _lanShare.Stop();
        else _lanShare.Start();
        RenderShareUi();
    }

    private void ShareCopyUrl_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_lanShare.Running) return;
        try
        {
            Clipboard.SetText(_lanShare.Url);
            ShowToast("\uE72D", L.T("Đã copy địa chỉ LAN"), _lanShare.Url, ms: 2000);
        }
        catch { }
    }

    private void SharePickFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Chọn file chia sẻ"),
            Multiselect = true,
        };
        if (ShowModalDialog(() => dlg.ShowDialog(this) == true) && dlg.FileNames.Length > 0)
        {
            if (!_lanShare.Running) _lanShare.Start();
            _lanShare.AddFiles(dlg.FileNames, _selectedShareDeviceId);
        }
    }

    private void SharePage_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            if (!_lanShare.Running) _lanShare.Start();
            _lanShare.AddFiles(files, _selectedShareDeviceId);
            e.Handled = true;
        }
    }

    private void ShareOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_lanShare.ReceiveFolder);
        try { Process.Start("explorer.exe", $"\"{_lanShare.ReceiveFolder}\""); } catch { }
    }

    private void ShareFirewall_Click(object sender, RoutedEventArgs e)
    {
        ShareFirewallButton.IsEnabled = false;
        _ = Task.Run(() =>
        {
            bool ok = LanShareService.OpenFirewallPort();
            Dispatcher.BeginInvoke(() =>
            {
                ShareFirewallButton.IsEnabled = true;
                ShareFirewallButton.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
                if (ok)
                    ShowToast("\uE73E", L.T("Đã mở cổng LAN Share (47892)"), L.T("Các thiết bị cùng Wi-Fi có thể quét QR truy cập ngay"), ms: 3000);
                else
                    ShowToast("\uE783", L.T("Chưa mở được Firewall"), L.T("Hãy bấm Yes ở hộp thoại quản trị (UAC) để cho phép cổng 47892"), ms: 3500);
            });
        });
    }

    private void ShareClearTransfers_Click(object sender, RoutedEventArgs e) => _lanShare.ClearTransfers();
}
