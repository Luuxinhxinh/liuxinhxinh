using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class PerfGuardrailTests
{
    [Fact]
    public void AllWindows_OverrideOnCreateAutomationPeer_ToPreventUiaTreeWalk()
    {
        var windowTypes = typeof(MainWindow).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(Window).IsAssignableFrom(t))
            .ToList();

        Assert.NotEmpty(windowTypes);
        foreach (var type in windowTypes)
        {
            var method = type.GetMethod("OnCreateAutomationPeer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            Assert.True(method != null, $"{type.Name} must override OnCreateAutomationPeer() returning NoSubtreeWindowAutomationPeer to avoid per-frame UIA walks.");
        }
    }

    [Fact]
    public void RubberStack_HiddenOrZeroSize_DoesNotSpamRetargetLoop()
    {
        Exception? failure = null;
        var t = new Thread(() =>
        {
            try
            {
                var stack = new RubberStack { Visibility = Visibility.Collapsed };
                var btn = new RadioButton { Content = "Home", IsChecked = true };
                stack.Children.Add(btn);
                stack.Measure(new Size(400, 40));
                stack.Arrange(new Rect(0, 0, 400, 40));

                var queued = typeof(RubberStack).GetField("_retargetQueued", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(queued);
                Assert.False((bool)queued!.GetValue(stack)!);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(15000), "STA test thread timed out");
        if (failure != null) throw failure;
    }

    [Fact]
    public void FpsGuard_DetectsSustainedDrops_AndRecoversAfterCooldown()
    {
        var guard = new FpsGuard();
        var t0 = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

        // 20 healthy 60fps frames must NOT trigger protection
        for (int i = 0; i < 20; i++)
            Assert.False(guard.Record(1.0 / 60.0, t0.AddMilliseconds(i * 16)));
        Assert.False(guard.IsProtected(t0.AddSeconds(1)));
        Assert.Equal(0, guard.TriggeredCount);

        // Sustained 25fps hitches MUST trigger 5s protection
        bool triggered = false;
        for (int i = 0; i < 20; i++)
            triggered |= guard.Record(0.040, t0.AddSeconds(2).AddMilliseconds(i * 40));

        Assert.True(triggered);
        Assert.True(guard.TriggeredCount >= 1);
        Assert.True(guard.IsProtected(t0.AddSeconds(4)));
        Assert.False(guard.IsProtected(t0.AddSeconds(9)));
    }
}
