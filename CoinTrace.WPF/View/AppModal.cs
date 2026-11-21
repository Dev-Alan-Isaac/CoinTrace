using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// The app's own modal layer: a glass card shown INSIDE the main window over a blurred, tinted scrim, instead of a
    /// separate Windows window. The calling code can wait for the answer (<see cref="Session.Wait"/>), so it works as a
    /// drop-in for <c>ShowDialog</c> / <c>MessageBox.Show</c>.
    ///
    /// The layer lives in MainWindow.xaml (<c>ModalScrim</c>, <c>ModalHost</c>, <c>ShellGrid</c>). While a modal is open the
    /// page behind it cannot be clicked or reached with Tab, and the page shortcuts are off (<see cref="IsOpen"/>).
    /// <see cref="Open"/> returns null when the layer is not available yet (start-up, closing); callers then fall back to
    /// the Windows dialog so a message is never lost.
    /// </summary>
    public static class AppModal
    {
        /// <summary>One open modal.</summary>
        public sealed class Session
        {
            internal FrameworkElement Card = null!;
            internal Action? OnEscape;
            internal Action? OnEnter;
            internal IInputElement? Previous;
            internal DispatcherFrame? Frame;
            internal bool Closed;

            /// <summary>Closes the modal and releases a caller that is waiting in <see cref="Wait"/>.</summary>
            public void Close() => AppModal.Close(this);

            /// <summary>Blocks the caller (the UI keeps running) until the modal is closed.</summary>
            public void Wait()
            {
                if (Closed) return;
                Frame = new DispatcherFrame();
                void Stop(object? s, EventArgs e) => Close();
                Dispatcher.CurrentDispatcher.ShutdownStarted += Stop;
                try { Dispatcher.PushFrame(Frame); }
                finally
                {
                    Dispatcher.CurrentDispatcher.ShutdownStarted -= Stop;
                    if (!Closed) Close();
                }
            }
        }

        /// <summary>Test harness only: lets a never-shown MainWindow host modals (rendered offscreen, no window on screen).</summary>
        public static bool AllowUnshownWindow { get; set; }

        private static readonly List<Session> Stack = new();
        private static Grid? _hookedHost;

        /// <summary>True while a modal is on screen (MainWindow ignores its page shortcuts then).</summary>
        public static bool IsOpen => Stack.Count > 0;

        /// <summary>
        /// Shows <paramref name="card"/> centred over the page. <paramref name="onEscape"/> runs on Esc; <paramref name="onEnter"/>
        /// on Enter when the focus is not on a button. Returns null when the in-app layer is not available.
        /// </summary>
        public static Session? Open(FrameworkElement card, Action? onEscape = null, Action? onEnter = null, IInputElement? focus = null)
        {
            if (!TryHost(out var scrim, out var host, out var shell)) return null;
            Hook(host);

            var session = new Session { Card = card, OnEscape = onEscape, OnEnter = onEnter };
            if (Stack.Count == 0)
            {
                session.Previous = Keyboard.FocusedElement;
                scrim.Visibility = Visibility.Visible;
                UiMotion.FadeIn(scrim, 0, 180);
                GlassBackdrop.Show(scrim);
                shell.IsHitTestVisible = false;
                host.Visibility = Visibility.Visible;
            }
            else
            {
                session.Previous = Stack[^1].Previous;
            }

            Stack.Add(session);
            host.Children.Add(card);
            UiMotion.FadeIn(card, 10, 200);

            host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (session.Closed) return;
                var target = focus ?? FirstFocusable(card);
                if (target != null) Keyboard.Focus(target);
            }));
            return session;
        }

        private static void Close(Session session)
        {
            if (session.Closed) return;
            session.Closed = true;
            Stack.Remove(session);

            if (TryHost(out var scrim, out var host, out var shell))
            {
                host.Children.Remove(session.Card);
                if (Stack.Count == 0)
                {
                    host.Visibility = Visibility.Collapsed;
                    GlassBackdrop.Hide(scrim);
                    scrim.Visibility = Visibility.Collapsed;
                    shell.IsHitTestVisible = true;
                    if (session.Previous is UIElement previous && previous.IsVisible && previous.Focusable) Keyboard.Focus(previous);
                }
            }
            if (session.Frame != null) session.Frame.Continue = false;
        }

        /// <summary>The shared look of a modal: a glass card whose shadow comes from a layer behind it (text stays crisp).</summary>
        public static FrameworkElement Card(UIElement content, double minWidth = 0, double maxWidth = double.PositiveInfinity, double? width = null)
        {
            var caster = new Border { CornerRadius = new CornerRadius(20), IsHitTestVisible = false };
            caster.SetResourceReference(Border.BackgroundProperty, "GlassHostBase");
            caster.SetResourceReference(UIElement.EffectProperty, "DepthShadowLg");

            var face = new Border
            {
                CornerRadius = new CornerRadius(20),
                BorderThickness = new Thickness(1, 1, 1, 2),
                Padding = new Thickness(24),
                Child = content,
            };
            face.SetResourceReference(Border.BackgroundProperty, "PopupBg");   // opaque: a modal must stay readable over any theme
            face.SetResourceReference(Border.BorderBrushProperty, "GlassEdgeBrush");

            var grid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(28),
                MinWidth = minWidth,
                MaxWidth = maxWidth,
            };
            if (width.HasValue)
            {
                // "width" is the widest the card may be: it fills the window up to that, and shrinks with a narrow window
                grid.MaxWidth = width.Value;
                grid.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            grid.Children.Add(caster);
            grid.Children.Add(face);
            KeyboardNavigation.SetTabNavigation(grid, KeyboardNavigationMode.Cycle);
            return grid;
        }

        // ------------------------------------------------------------------ plumbing

        private static bool TryHost(out Border scrim, out Grid host, out FrameworkElement shell)
        {
            scrim = null!; host = null!; shell = null!;
            var window = Application.Current?.MainWindow;
            // A window that is not on screen yet would swallow the message and hang the caller, so it must be shown
            // (AllowUnshownWindow is only for the offscreen test harness).
            if (window == null || (!AllowUnshownWindow && (!window.IsLoaded || !window.IsVisible))) return false;
            if (window.FindName("ModalScrim") is not Border s || window.FindName("ModalHost") is not Grid h || window.FindName("ShellGrid") is not FrameworkElement g) return false;
            scrim = s; host = h; shell = g;
            return true;
        }

        private static void Hook(Grid host)
        {
            if (ReferenceEquals(_hookedHost, host)) return;
            _hookedHost = host;

            host.PreviewKeyDown += (_, e) =>
            {
                if (Stack.Count == 0) return;
                var top = Stack[^1];
                if (e.Key == Key.Escape && top.OnEscape != null)
                {
                    top.OnEscape();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && top.OnEnter != null && Keyboard.FocusedElement is not (ButtonBase or ComboBox or TextBox { AcceptsReturn: true }))
                {
                    top.OnEnter();
                    e.Handled = true;
                }
            };

            // Keep the keyboard inside the card: a Tab or click must not move the focus to the page behind.
            host.PreviewLostKeyboardFocus += (_, e) =>
            {
                if (Stack.Count == 0) return;
                if (e.NewFocus is DependencyObject target && !IsInside(Stack[^1].Card, target)) e.Handled = true;
            };
        }

        private static bool IsInside(DependencyObject root, DependencyObject node)
        {
            for (DependencyObject? d = node; d != null; d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (ReferenceEquals(d, root)) return true;
            return false;
        }

        private static IInputElement? FirstFocusable(DependencyObject root)
        {
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (child is UIElement { Focusable: true, IsVisible: true, IsEnabled: true } ui && child is Control) return ui;
                var inner = FirstFocusable(child);
                if (inner != null) return inner;
            }
            return null;
        }
    }
}
