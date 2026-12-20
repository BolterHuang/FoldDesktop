using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FoldDesktop.Core;
using FoldDesktop.Windows;
using Xunit;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;

namespace FoldDesktop.Tests;

[CollectionDefinition("Settings", DisableParallelization = true)]
public class SettingsCollection { }

[Collection("Settings")]
public class AppearanceTests
{
    [Fact]
    public void AppearancePage_SelectsById_PreviewsWithoutReloading_AndSavesOnClose()
    {
        OnDispatcher(() =>
        {
            ConfigStore.Load();
            ConfigStore.Stacks.Clear();
            ConfigStore.Settings.BlurRadius = 20;
            ConfigStore.Settings.BorderWidth = 1.5;
            var first = ConfigStore.CreateStack("工作", false);
            var second = ConfigStore.CreateStack("娱乐", false);
            ConfigStore.SaveStacks();
            var window = (SettingsWindow)Activator.CreateInstance(typeof(SettingsWindow), nonPublic: true)!;
            T Find<T>(string name) => (T)window.FindName(name);
            var list = Find<ListBox>("StackList");
            var picker = Find<ComboBox>("StyleStackPicker");
            var follow = Find<CheckBox>("StackFollowCheck");
            var blur = Find<Slider>("StackBlurSlider");
            var width = Find<Slider>("StackBorderSlider");
            var globalBlur = Find<Slider>("BlurSlider");
            int reloads = 0;
            void Reload() => reloads++;
            ConfigStore.ConfigChanged += Reload;
            try
            {
                Find<System.Windows.Controls.RadioButton>("NavAppearance").IsChecked = true;
                var root = Find<Grid>("Root");
                root.Measure(new System.Windows.Size(window.Width, window.Height));
                root.Arrange(new Rect(0, 0, window.Width, window.Height));
                root.UpdateLayout();
                Assert.True(picker.ActualWidth > 0);
                Assert.Same(first, picker.SelectedItem);
                Assert.True(follow.IsChecked);
                Assert.Equal(20, blur.Value);
                picker.SelectedIndex = 1;
                Assert.Same(second, list.SelectedItem);
                for (int i = 0; i <= 64; ++i) blur.Value = i;
                width.Value = 4.5;
                Assert.False(follow.IsChecked);
                Assert.Equal(64, second.BlurRadius);
                Assert.Equal(4.5, second.BorderWidth);
                Assert.Null(first.BlurRadius);
                globalBlur.Value = 9;
                Assert.Equal(64, blur.Value);
                Assert.Equal(0, reloads);
                Assert.DoesNotContain("\"blurRadius\": 64", File.ReadAllText(Path.Combine(ConfigStore.Root, "stacks.json")));
                list.SelectedIndex = 0;
                Assert.Same(first, picker.SelectedItem);
                Assert.True(follow.IsChecked);
                Assert.Equal(9, blur.Value);
                globalBlur.Value = 30;
                Assert.Equal(30, blur.Value);
                width.Value = 0;
                Assert.False(follow.IsChecked);
                Assert.Equal(0, first.BorderWidth);
                follow.IsChecked = true;
                Assert.Null(first.BlurRadius);
                Assert.Null(first.BorderWidth);
                Assert.Null(first.BorderColor);
                Assert.Equal(1.5, width.Value);
                var blue = (Border)Find<StackPanel>("ColorRow").Children[2];
                blue.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                    { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                Assert.False(follow.IsChecked);
                Assert.Equal("#0A84FF", first.BorderColor);
                Assert.Null(second.BorderColor);
                follow.IsChecked = true;
                Assert.Null(first.BorderColor);
                picker.SelectedIndex = 1;
                second.Name = "设计";
                ConfigStore.RaiseChanged();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Same(second, picker.SelectedItem);
                Assert.Equal(64, blur.Value);
                blur.Value = 0;
            }
            finally
            {
                ConfigStore.ConfigChanged -= Reload;
                window.Close();
            }
            ConfigStore.Load();
            Assert.Equal(30, ConfigStore.Settings.BlurRadius);
            Assert.Null(ConfigStore.Stacks[0].BlurRadius);
            Assert.Equal(0, ConfigStore.Stacks[1].BlurRadius);
            Assert.Equal(4.5, ConfigStore.Stacks[1].BorderWidth);
        });
    }

    [Fact]
    public void EmptyPage_OffersCreation_AndRecoversAfterAddAndDelete()
    {
        OnDispatcher(() =>
        {
            ConfigStore.Stacks.Clear();
            var window = (SettingsWindow)Activator.CreateInstance(typeof(SettingsWindow), nonPublic: true)!;
            try
            {
                var picker = (ComboBox)window.FindName("StyleStackPicker");
                var empty = (StackPanel)window.FindName("EmptyStylePanel");
                Assert.Equal(Visibility.Visible, empty.Visibility);
                Assert.Equal(Visibility.Collapsed, picker.Visibility);
                var a = ConfigStore.CreateStack("一", false);
                var b = ConfigStore.CreateStack("二", false);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Equal(Visibility.Collapsed, empty.Visibility);
                Assert.Same(a, picker.SelectedItem);
                ConfigStore.DeleteStack(a);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Same(b, picker.SelectedItem);
                ConfigStore.DeleteStack(b);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Equal(Visibility.Visible, empty.Visibility);
                Assert.Null(picker.SelectedItem);
            }
            finally { window.Close(); }
        });
    }

    private static void OnDispatcher(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
