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
*/

#endregion License Information (GPL v3)

#nullable enable

using ShareX.HelpersLib;
using ShareX.HistoryLib;
using System;
using System.IO;
using System.Linq;

namespace ShareX;

/// <summary>Why a task rename was refused by <see cref="TaskRenameManager.TryRename"/>.</summary>
public enum TaskRenameError
{
    None,
    TaskWorking,
    NoFile,
    FileMissing,
    InvalidName,
    SameName,
    AlreadyExists,
    FileInUse,
    Failed
}

public readonly record struct TaskRenameResult(TaskRenameError Error, string NewPath, string Detail);

/// <summary>
/// Renames the file a finished task points at, then repoints the task, its recent-task entry and
/// its history row. The interactive parts (prompt, saving recent tasks) live in the main window.
/// </summary>
public static class TaskRenameManager
{
    /// <summary>Turns what the user typed into a full new path next to the original file.</summary>
    public static bool TryBuildNewPath(string originalPath, string input, out string newPath, out TaskRenameError error)
    {
        newPath = string.Empty;
        error = TaskRenameError.InvalidName;

        string originalName = Path.GetFileName(originalPath);
        string extension = Path.GetExtension(originalName);

        string name = (input ?? string.Empty).Trim();
        if (extension.Length > 0 && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            // Only the file's real extension is treated as "already typed": "a.tar.png" -> "a.tar".
            name = name.Substring(0, name.Length - extension.Length);
        }

        // Whatever is left becomes the whole stem, so empty (or whitespace-only) names and
        // stems made only of dots are refused instead of producing hidden ".png"-style files.
        if (name.Length == 0 || name.Trim('.').Length == 0)
        {
            return false;
        }

        string newName = name + extension;

        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        if (newName.EndsWith('.') || newName.EndsWith(' '))
        {
            return false;
        }

        string? directory = Path.GetDirectoryName(originalPath);
        if (string.IsNullOrEmpty(directory))
        {
            return false;
        }

        string candidate = Path.Combine(directory, newName);
        if (!string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(originalPath), StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(candidate) || Directory.Exists(candidate)))
        {
            error = TaskRenameError.AlreadyExists;
            return false;
        }

        newPath = candidate;
        error = TaskRenameError.None;
        return true;
    }

    /// <summary>
    /// Moves the file and updates the task and history. Never overwrites an existing file.
    /// Must be called on the UI thread because it repoints live task state.
    /// </summary>
    public static TaskRenameResult TryRename(WorkerTask task, string input)
    {
        if (task.IsWorking || task.Status == TaskStatus.Preparing || task.Status == TaskStatus.InQueue)
        {
            return new TaskRenameResult(TaskRenameError.TaskWorking, string.Empty, string.Empty);
        }

        return TryRenameFile(task.Info, task.Info?.FilePath ?? string.Empty, input);
    }

    /// <summary>
    /// Moves the file the task is pointing at. On success the <see cref="TaskInfo"/> is repointed at the
    /// new path, which also refreshes its <see cref="TaskInfo.FileName"/>, and matching history rows follow.
    /// </summary>
    public static TaskRenameResult TryRenameFile(TaskInfo? info, string oldPath, string input)
    {
        if (info == null)
        {
            return new TaskRenameResult(TaskRenameError.NoFile, string.Empty, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(oldPath) || !File.Exists(oldPath))
        {
            return new TaskRenameResult(TaskRenameError.FileMissing, string.Empty, string.Empty);
        }

        if (!TryBuildNewPath(oldPath, input, out string newPath, out TaskRenameError error))
        {
            return new TaskRenameResult(error, string.Empty, string.Empty);
        }

        // A name that differs only by case (e.g. Shot -> shot) is the same file on Windows:
        // File.Move would report success while nothing changes, so treat it as "nothing to do".
        if (string.Equals(Path.GetFileName(newPath), Path.GetFileName(oldPath), StringComparison.OrdinalIgnoreCase))
        {
            return new TaskRenameResult(TaskRenameError.SameName, oldPath, string.Empty);
        }

        // File.Move without overwrite throws if the target appears between the check and the move.
        try
        {
            File.Move(oldPath, newPath, overwrite: false);
        }
        catch (IOException ex) when (File.Exists(newPath))
        {
            return new TaskRenameResult(TaskRenameError.AlreadyExists, string.Empty, ex.Message);
        }
        catch (IOException ex)
        {
            return new TaskRenameResult(TaskRenameError.FileInUse, string.Empty, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new TaskRenameResult(TaskRenameError.Failed, string.Empty, ex.Message);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            return new TaskRenameResult(TaskRenameError.Failed, string.Empty, ex.Message);
        }

        info.FilePath = newPath;
        TaskManager.RecentManager.UpdateFilePath(oldPath, newPath);

        // History rows written for local files with ShareX's default settings hold the file path; URLs are
        // left alone so a row that also carries an upload URL is not rewritten unnecessarily here.
        try
        {
            UpdateHistory(oldPath, newPath);
        }
        catch (Exception ex)
        {
            // The file is already renamed; a stale history row must not undo that.
            DebugHelper.WriteException(ex);
        }

        return new TaskRenameResult(TaskRenameError.None, newPath, string.Empty);
    }

    private static void UpdateHistory(string oldPath, string newPath)
    {
        HistoryManagerSQLite? historyManager = ApplicationState.HistoryManager;
        if (historyManager == null)
        {
            return;
        }

        HistoryItem[] items = historyManager.GetHistoryItems().Where(item =>
            !string.IsNullOrEmpty(item.FilePath) &&
            string.Equals(item.FilePath, oldPath, StringComparison.OrdinalIgnoreCase)).ToArray();

        foreach (HistoryItem item in items)
        {
            item.FilePath = newPath;
            if (!string.IsNullOrEmpty(item.FileName))
            {
                item.FileName = Path.GetFileName(newPath);
            }

            historyManager.Edit(item);
        }
    }
}
