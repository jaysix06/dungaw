using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// Control volume (a tab's right-click menu): one tab's volume, 0 to 200%, and
/// its tone (Default, Voice Boost, Bass Boost). It applies as you move it.
public sealed partial class MainWindow
{
    static readonly string[] SoundPresetNames =
        [TabSound.Name(SoundPreset.Default), TabSound.Name(SoundPreset.VoiceBoost), TabSound.Name(SoundPreset.BassBoost)];

    void ShowSoundFlyout(Tab tab, FrameworkElement anchor)
    {
        var percent = new TextBlock
        {
            Text = $"{tab.Sound.Volume}%", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Palette.Brush("TextBrush"), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var heading = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        heading.Children.Add(new TextBlock { Text = "Volume", Style = StyleOf("CaptionText"), VerticalAlignment = VerticalAlignment.Center });
        heading.Children.Add(percent);

        var slider = new Slider
        {
            Minimum = 0, Maximum = TabSound.Max, StepFrequency = 1, Value = tab.Sound.Volume,
            IsThumbToolTipEnabled = false, Margin = new Thickness(2, -6, 2, -4),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, "Volume");

        // While one change is on its way to the page, only the latest one waits.
        bool sending = false;
        TabSound? waiting = null;
        async void Send(TabSound sound)
        {
            if (sending) { waiting = sound; return; }
            sending = true;
            try
            {
                await _pages.SetSoundAsync(tab, sound);
                while (waiting is { } next)
                {
                    waiting = null;
                    await _pages.SetSoundAsync(tab, next);
                }
            }
            catch (Exception ex) { App.Debug("sound: " + ex.Message); }
            finally { sending = false; }
        }

        bool snapping = false;
        slider.ValueChanged += (_, e) =>
        {
            if (snapping) return;
            int volume = TabSound.Snap(e.NewValue);
            // Held at 100 when it's that close, and in fives.
            if (Math.Abs(slider.Value - volume) > 0.01) { snapping = true; slider.Value = volume; snapping = false; }
            percent.Text = $"{volume}%";
            var sound = (waiting ?? tab.Sound) with { Volume = volume };
            if (sound != (waiting ?? tab.Sound)) Send(sound);
        };

        var presets = Segmented(SoundPresetNames, (int)tab.Sound.Preset,
            i => Send((waiting ?? tab.Sound) with { Preset = (SoundPreset)i }));

        var panel = new StackPanel { Width = 280, Spacing = 12, Padding = new Thickness(4, 6, 4, 4) };
        panel.Children.Add(heading);
        panel.Children.Add(slider);
        panel.Children.Add(presets);
        if (tab.IsSilenced)
            panel.Children.Add(new TextBlock { Text = "This tab is muted.", Style = StyleOf("CardNote"), Margin = new Thickness(2, 0, 2, 0) });

        var flyout = GlassLook.Dress(new Flyout { Content = panel });
        // Beside a tab in the sidebar, below one along the top.
        bool onTop = IsInside(anchor, TopTabsView) || IsInside(anchor, TopPinnedView);
        flyout.Placement = onTop ? FlyoutPlacementMode.BottomEdgeAlignedLeft : FlyoutPlacementMode.RightEdgeAlignedTop;
        flyout.Opened += (_, _) =>
        {
            Motion.Stagger(panel.Children, 0, 30, 10, 380);
            slider.Focus(FocusState.Programmatic);
        };
        ReturnKeyboardAfter(flyout);
        flyout.ShowAt(anchor);
    }
}
