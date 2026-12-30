# 💾 FloppyLab

[简体中文](README.md) · English　|　**v1.0.3** · Windows 11 x64 · 3.5-inch 1.44 MB · FAT12

FloppyLab is a Windows utility for scanning and formatting floppy disks. It shows the read status of each track, supports compatible USB floppy drives, and can write a blank FAT12 file system and verify every byte. The application interface is in Simplified Chinese.

> [!WARNING]
> **To inspect a disk, choose 只读扫描 (read-only scan).** All three other operations erase the entire disk, including the FAT12 rebuild. If you need to recover files, stop writing to the disk. FloppyLab cannot recover files or repair physical damage.

![FloppyLab showing a track map on the left and operation buttons on the right](docs/floppylab.png)

*The screenshot uses simulated data. Version 1.0.3 has passed simulated tests. It has yet to be verified on a physical Windows PC with a real floppy drive.*

## Build from source

Use 64-bit Windows with the .NET Framework 4.8 C# compiler. Clone the repository or extract its ZIP archive. Open Command Prompt in the repository root and run the following command.

```bat
src\build.cmd
```

The build creates `FloppyLab-local.exe` in the repository root. The executable is unsigned and requests administrator privileges for direct drive access. Check the source before running it.

## Inspect a disk

1. Connect the drive and insert a 3.5-inch 1.44 MB disk. Stop if you see mold or loose particles, or hear persistent scraping.
2. Start FloppyLab and select **刷新检测** (refresh). Check the drive letter, device name and media size. Refresh after each disk change.
3. Select **只读扫描** (read-only scan). The grid shows 160 tracks. Each pair represents one cylinder with head 0 on the left and head 1 on the right.
4. Read the log. Gray cells are untested. If the scan stopped early, zero reported failures tells you nothing about the remaining tracks.

Windows must identify the device as a standard floppy drive. The application disables writes if it cannot obtain a media change count or confirm write access. A count of zero is valid.

## Operations

| Button | What it does | Erases data |
| --- | --- | --- |
| 只读扫描 | Reads up to 160 tracks. Stops after four consecutive common read errors. | No |
| 整盘格式化 + 校验 | Formats all tracks in one driver request. Individual progress is unavailable while waiting. | Yes |
| 逐磁道格式化 + 校验 | Formats one track per request, pausing 500 ms after each success. | Yes |
| 重建 FAT12 + 校验 | Overwrites all sectors with a blank FAT12 image, skipping track formatting. | Yes |

Choose just one write mode and use only a disk you can erase. Check the target drive letter before entering the confirmation text. Each write mode writes 1,474,560 bytes and reads them back for comparison. Purple means a format request succeeded, blue means written, and dark green means verified. Look for **全盘回读校验通过** to confirm that the entire disk matched.

**Keep the disk inserted and the drive powered and connected during an operation.** The **停止操作** button blocks further writes and requests cancellation. The driver may take time to return. Stopping cannot undo earlier writes.

## Troubleshooting

- **Windows 1785** means the system could not recognize the medium. If the first track failed, the other tracks remain untested. Try a different drive if available.
- **Windows 121** indicates a timeout. Check the log for the step that failed. Only a media change query returning 121 is retried, after one second and then two seconds. Formatting and data writes are never automatically resubmitted.
- **An indeterminate progress bar** can mean the driver is still processing a request. Check the log. The limits are 30 seconds for ordinary requests, 60 seconds for a single track, five minutes for a whole-disk format request and 15 minutes for the operation. The application requests cancellation at the limit. The driver determines when control returns.

For bug reports, include the app version, Windows version, drive model, operation and a log with personal information removed. Please leave out disk images.

## Development and testing

Run `src\test.cmd` from the repository root. The tests use an in-memory disk and require no floppy drive. On success, the script reports `54 checks passed.` and prints the location of `test.img` in a temporary directory.

| Source | Responsibility |
| --- | --- |
| [Main.cs](src/Main.cs) | Windows Forms interface, drive selection and erase confirmation |
| [Device.cs](src/Device.cs) | Device mapping, locking, media checks and driver calls |
| [Engine.cs](src/Engine.cs) | Track scanning, FAT12 image generation and readback comparison |
| [IoWatch.cs](src/IoWatch.cs) | Timeouts, cancellation and media change checks |
| [Tests.cs](src/Tests.cs) | Simulated I/O, error injection and safeguard tests |

The icon and elevation manifest are bundled in `src/app.res`. To regenerate it, run `python resources.py` with Python 3 from the `src` directory.

## License

No open-source license has been added to this repository.
