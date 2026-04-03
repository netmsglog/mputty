using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuPuTTY
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const uint WM_SETFOCUS = 0x0007;
        public const uint WM_NCACTIVATE = 0x0086;
        public const uint WM_ACTIVATE = 0x0006;
        public const int WA_INACTIVE = 0;
        public const int WA_ACTIVE = 1;
        public const int WS_EX_NOPARENTNOTIFY = 0x00000004;
        public const int WS_CHILD = 0x40000000;
        public const int WS_VISIBLE = 0x10000000;
        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;
        private const int EmbeddedOffsetX = -14;
        private const int EmbeddedOffsetY = 23;

        /// <summary>
        /// Reparent a window into a WinForms control and keep the PuTTY title bar visible.
        /// </summary>
        public static void EmbedWindow(IntPtr childHwnd, Control parent)
        {
            SetParent(childHwnd, parent.Handle);

            int style = GetWindowLong(childHwnd, GWL_STYLE);
            style = style | WS_CHILD | WS_VISIBLE;
            SetWindowLong(childHwnd, GWL_STYLE, style);

            // Clear WS_EX_NOPARENTNOTIFY so parent receives WM_PARENTNOTIFY on clicks
            int exStyle = GetWindowLong(childHwnd, GWL_EXSTYLE);
            exStyle = exStyle & ~WS_EX_NOPARENTNOTIFY;
            SetWindowLong(childHwnd, GWL_EXSTYLE, exStyle);

            SetWindowPos(
                childHwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

            FitToParent(childHwnd, parent);
        }

        /// <summary>
        /// Resize an embedded window to fill its parent control.
        /// </summary>
        public static void FitToParent(IntPtr childHwnd, Control parent)
        {
            if (childHwnd != IntPtr.Zero && parent != null)
                MoveWindow(
                    childHwnd,
                    EmbeddedOffsetX,
                    EmbeddedOffsetY,
                    parent.ClientSize.Width - EmbeddedOffsetX,
                    parent.ClientSize.Height - EmbeddedOffsetY,
                    true);
        }

        public static void TryFocusWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                return;

            SetFocus(hwnd);
            SendMessage(hwnd, WM_NCACTIVATE, (IntPtr)1, IntPtr.Zero);
            SendMessage(hwnd, WM_ACTIVATE, (IntPtr)WA_ACTIVE, IntPtr.Zero);
            SendMessage(hwnd, WM_SETFOCUS, IntPtr.Zero, IntPtr.Zero);
            SetFocus(hwnd);
        }
    }
}
