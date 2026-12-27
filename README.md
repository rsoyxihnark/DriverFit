# DriverFit

Point it at a folder of Windows drivers. It tells you which ones fit this PC, and whether any of them is newer than what you already run.

Download `DriverFit.exe` from [Releases](https://github.com/rsoyxihnark/DriverFit/releases/latest) and put it in a folder of its own. There is no installer. The program isn't signed, so Windows may show a warning the first time you start it.

Start it, then choose a folder or drop one on the window. Subfolders are included, linked folders are left out. Nothing gets installed or changed.

The coloured strip shows how long each list is. Click a piece of it to open that list. The search looks through all lists at once, and the number on each tab tells how many matches it has.

## What the lists mean

| List | Meaning |
| --- | --- |
| No driver yet | The device has no driver and the folder has one. Only shown when there is such a device. |
| Newer than yours | The folder has a newer version of the driver you run. |
| Older than yours | You already run something newer than every copy in the folder. |
| Same as yours | The folder has the version you run. |
| Not for this PC | The file fits none of your connected devices. The list says why. |
| Different driver | Another driver, or an add-on, that also fits the device. Being listed here doesn't mean you should install it. |

"Newer" follows Windows' own rule: the date counts first, then the version number.

A driver under "Not for this PC" can still be installed, for example for a phone that isn't plugged in. When the installed version is another one, the row has a green label: "Folder is newer" or "PC is newer". No label means that both are the same, or that the driver isn't installed.

## Sorting

Click "File" above the list to sort by the name of the driver file, A to Z. Click it again for Z to A. "Your device" or "Why not" brings back the usual order. The choice counts for all lists and is remembered.

Rows with a green label always come first, in the same order among each other.

## Keys

| Key | What it does |
| --- | --- |
| Ctrl+O | Choose a folder |
| F5 | Check again |
| Esc | Stop a check, or clear the search |
| Ctrl+F | Search |
| Ctrl+Tab | Next list |
| Enter or double-click | Show the driver file in its folder |
| Ctrl+C | Copy the selected row as text |

## Ignored subfolders

Subfolders with `@ QM - Archived` or `@  Rollback Station` in their name are always left out, and the line below the headline says so. To check one of them anyway, choose that folder itself.

To change the names, close DriverFit and edit the `ignore=` lines in `DriverFit.settings.txt`, one name for each line. A single empty `ignore=` line ignores nothing.

## How it decides

DriverFit has no matching rules of its own. Windows reads the driver file, picks the part meant for this version of Windows, and says whether the file fits a device and how well. DriverFit only narrows down which pairs are worth asking about, and shows the answers.

Add-ons (extension drivers) are the exception. Windows gives no answer for those, so DriverFit compares the hardware names itself.

## Limits

- Files with a path longer than about 260 characters can't be read, because Windows' driver reader doesn't accept them.
- It needs 64-bit Windows 10 or 11.

## Files it writes

Only `DriverFit.settings.txt`, next to the program. It holds the last folder you checked, the place of the window, the order of the lists, and the subfolders to ignore.

## Building and testing

- `build.cmd` makes `DriverFit.exe` with the compiler that is part of Windows. Close DriverFit first.
- `test.cmd "D:\folder with drivers"` asks Windows about every device and every file, and reports each case where DriverFit says something else.
