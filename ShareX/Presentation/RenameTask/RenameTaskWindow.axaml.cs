#region License Information (GPL v3)

/*
    ShareX - A program that allows you to take screenshots and share any file type
    Copyright (c) 2007-2026 ShareX Team

    This program is free software; you can redistribute it and/or
    modify it under the terms of the GNU General Public License
    as published by the Free Software Foundation; either version 2
    of the License, or (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

    Optionally you can also view the license at <http://www.gnu.org/licenses/>.
*/

#endregion License Information (GPL v3)

#nullable enable

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ShareX.AvaloniaUI.Theming;
using ShareX.Localization;
using System;
using System.IO;

namespace ShareX;

/// <summary>
/// Prompts for a new file name for one task. The name is entered without its extension; the
/// extension is always kept. If <see cref="TryRename"/> refuses, the window stays open and
/// shows the reason so the user can correct the name without losing what they typed.
/// </summary>
public partial class RenameTaskWindow : Window
{
    private readonly Func<string, string?> _tryRename;
    private readonly string _originalNameWithoutExtension;
    private bool _busy;
    private bool _done;

    /// <summary>Used by the XAML previewer only.</summary>
    public RenameTaskWindow() : this("ShareX.png", _ => null)
    {
    }

    public RenameTaskWindow(string fileName, Func<string, string?> tryRename)
    {
        _tryRename = tryRename;
        _originalNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);

        InitializeComponent();
        RequestedThemeVariant = ThemeManager.GetCurrentTheme();

        OriginalNameText.Text = string.Format(Strings.RenameTaskWindow_OriginalFileName, fileName);
        ToolTip.SetTip(OriginalNameText, fileName);
        NameTextBox.Text = _originalNameWithoutExtension;

        Opened += (_, _) =>
        {
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    private void OnNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_busy)
        {
            ErrorText.Text = string.Empty;
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Confirm();

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            // Handled here so the window's default button does not also fire.
            e.Handled = true;
            Confirm();
        }
    }

    private void Confirm()
    {
        if (_busy || _done)
        {
            return;
        }

        string input = (NameTextBox.Text ?? string.Empty).Trim();
        if (input.Length == 0)
        {
            ErrorText.Text = Strings.RenameTaskWindow_FileNameEmpty;
            return;
        }

        if (string.Equals(input, _originalNameWithoutExtension, StringComparison.Ordinal))
        {
            Close();
            return;
        }

        _busy = true;
        ConfirmButton.IsEnabled = false;
        ErrorText.Text = string.Empty;

        string? error;
        try
        {
            error = _tryRename(input);
        }
        catch (Exception ex)
        {
            error = string.Format(Strings.RenameTaskWindow_UnexpectedError, ex.Message);
        }
        finally
        {
            _busy = false;
        }

        if (string.IsNullOrEmpty(error))
        {
            _done = true;
            Close();
            return;
        }

        ConfirmButton.IsEnabled = true;
        ErrorText.Text = error;
        NameTextBox.Focus();
        NameTextBox.SelectAll();
    }
}
