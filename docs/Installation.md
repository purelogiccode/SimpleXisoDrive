# Installation

This page is the one-stop install guide for every platform: the .NET runtime, the mount driver
(Dokan on Windows, FUSE 3 on Linux, macFUSE on macOS), the application itself, and the first run.
For Linux/macOS usage details see [Linux and macOS](Linux-and-macOS).

---

## System requirements

| Requirement | Details |
| --- | --- |
| Operating system | Windows 10 or 11 (x64/ARM64), Linux (x64/ARM64), macOS Apple silicon (Intel builds from source) |
| Runtime | .NET 11.0 Runtime (base runtime; self-contained builds bundle it) |
| Mount driver | Windows: Dokan 2.1.0 or newer; Linux: FUSE 3 (`libfuse3` plus the `fuse3` tools); macOS: macFUSE |
| Privileges | Windows drive-letter mounts are most reliable elevated; Linux FUSE does not need `sudo`; macOS requires allowing the macFUSE system extension |
| Disk usage | A few MB for the application; images are streamed, not copied |

SimpleXisoDrive does not require a GPU, does not install a service of its own, and does not modify
the images it opens.

---

## Step 1 - Install the .NET 11.0 Runtime (all platforms)

Framework-dependent builds require the **.NET 11.0 Runtime** (the base runtime; the Desktop
Runtime also works but is not required).

1. Open <https://dotnet.microsoft.com/download/dotnet/11.0>.
2. Choose the **.NET Runtime** for your architecture (`x64` or `ARM64`).
3. Install it.
4. Verify the installation:

   ```shell
   dotnet --list-runtimes
   ```

   Look for an entry such as `Microsoft.NETCore.App 11.x.x`.

Self-contained release builds bundle the runtime and do not require this step.

---

## Step 2 - Install the mount driver

### Windows - Dokan

SimpleXisoDrive cannot run on Windows without Dokan **2.1.0 or newer**. The application checks for
`%SystemRoot%\System32\dokan2.dll` at startup and verifies that it exports the entry point DokanNet
uses. If the file is missing or the installed runtime is older than 2.1.0, the application exits
with instructions instead of attempting a mount that would fail.

1. Open the Dokan releases page:
   <https://github.com/dokan-dev/dokany/releases>
2. Download the Dokan installer that matches your Windows architecture.
3. Run the installer and accept the default options. The default installation includes
   `dokan2.dll` and the `dokan2.sys` driver.
4. **Restart your computer** when prompted. The driver is not active until the system restarts.

To verify the installation manually, open a PowerShell window and run:

```powershell
Test-Path "$env:SystemRoot\System32\dokan2.dll"
(Get-Item "$env:SystemRoot\System32\dokan2.dll").VersionInfo.FileVersion
Test-Path "$env:SystemRoot\System32\drivers\dokan2.sys"
```

Both `Test-Path` commands should print `True`, and the file version should be `2.1.0.1000` or newer.
If only `dokan2.dll` is present, the application still runs but prints a warning that the driver
(`dokan2.sys`) was not found; mounting may fail in that case.

### Linux - FUSE 3

Linux mounting uses FUSE 3: the `libfuse3` library plus the `fuse3` tools that provide
`fusermount3`.

```shell
# Debian / Ubuntu
sudo apt install libfuse3-3 fuse3

# Fedora
sudo dnf install fuse3 fuse3-libs

# Arch
sudo pacman -S fuse3
```

Verify that the kernel device exists:

```shell
ls -l /dev/fuse
```

If it is missing, load the module with `sudo modprobe fuse`. The application searches for the FUSE
library in the standard locations; set `LIBFUSESHARP_LIBRARY` to an explicit path if it
lives somewhere else.

### macOS - macFUSE

1. Download and install macFUSE from <https://macfuse.io>.
2. Allow the system extension when macOS prompts for it (the installer restarts the system).
3. On macOS 15.4 or later, choose the FSKit backend when prompted; it needs no kernel extension.

macOS may quarantine a downloaded binary. If it refuses to start, remove the attribute:

```shell
xattr -d com.apple.quarantine SimpleXisoDrive
```

---

## Step 3 - Install SimpleXisoDrive

Download the package for your platform and architecture from
<https://github.com/purelogiccode/SimpleXisoDrive/releases>:

| Platform | Package | Typical devices |
| --- | --- | --- |
| Windows x86-64 | `release_<version>_win-x64.zip` | Most desktops and laptops |
| Windows on ARM | `release_<version>_win-arm64.zip` | Surface Pro X, Snapdragon-based laptops |
| Linux x86-64 | `release_<version>_linux-x64.AppImage`, `.tar.gz`, `.deb`, `.rpm` | Most distributions |
| Linux ARM64 | `release_<version>_linux-arm64.AppImage`, `.tar.gz`, `.deb`, `.rpm` | Raspberry Pi 4/5 (64-bit), ARM servers |
| macOS Apple silicon | `release_<version>_osx-arm64.dmg` | M-series Macs |

### Windows and Linux archives

- **Windows:** extract the zip to a folder of your choice, for example `C:\Tools\SimpleXisoDrive`,
  and run `SimpleXisoDrive.exe`. Each zip contains the single-file executable plus `ReadMe.md`,
  `LICENSE.txt` and `WhatsNew.md`.
- **Linux tar.gz:** extract it to a folder such as `~/opt/simplexisodrive`; the executable bit is
  already set. Each archive contains the single-file executable plus the documentation.

> **Tip:** Do not extract the Windows application directly into `C:\Program Files` if you intend
> to run it without administrator rights. Logs are written next to the executable when that folder
> is writable; otherwise they go to `%LOCALAPPDATA%\SimpleXisoDrive`.

### Linux packages

The `.deb` and `.rpm` packages install `SimpleXisoDrive` to `/usr/bin` and documentation to
`/usr/share/doc/simplexisodrive`:

```shell
# Debian / Ubuntu
sudo apt install ./release_<version>_linux-x64.deb

# Fedora / RHEL
sudo dnf install ./release_<version>_linux-x64.rpm
```

The AppImage is portable and needs no installation:

```shell
chmod +x release_<version>_linux-x64.AppImage
./release_<version>_linux-x64.AppImage --help
```

Both package types depend on FUSE 3 (`libfuse3-3` or `fuse3-libs`) and recommend the .NET 11
runtime. Install the runtime first if it is not already available.

### macOS Apple silicon

Open the dmg and copy or run `SimpleXisoDrive` from Terminal. The download is unsigned; if macOS
quarantines it, remove the attribute:

```shell
xattr -d com.apple.quarantine SimpleXisoDrive
```

macOS Intel builds are no longer published. Build the `osx-x64` target from source if you need one.

---

## Step 4 - First run

### Windows

Open a terminal and run:

```shell
SimpleXisoDrive.exe
```

With no arguments the application prints its usage information and a reminder that you can drag and
drop an ISO/XISO/CISO/CCI, CHD, ZAR or GOD/SVOD container onto the executable. The console uses a
green-on-black theme and remains open until you press a key.

For a first real mount:

```shell
SimpleXisoDrive.exe "D:\Games\MyGame.iso" Z:
```

See [Getting Started](Getting-Started) for a guided walkthrough.

### Linux and macOS

```shell
SimpleXisoDrive ~/Games/MyGame.iso ~/mnt/mygame
```

When the mount path is omitted, a temporary directory is created and printed after mounting. The
mount stays attached to the terminal; `Ctrl+C` (or `fusermount3 -u` / `umount`) unmounts cleanly.
See [Linux and macOS](Linux-and-macOS) for the full platform guide.

---

## Upgrading

1. Close any running instance of SimpleXisoDrive (press a key or `Ctrl+C` to unmount first).
2. Replace the application files with the new release, or upgrade the package with
   `sudo apt upgrade simplexisodrive` / `sudo dnf upgrade simplexisodrive`.
3. Your `logs`, `error.log`, and `critical_error.log` files can be deleted or kept; they are not
   configuration. They live next to the executable in portable builds, or in the per-user
   application-data directory for installed packages and AppImages.

The application checks GitHub for newer releases on every start and offers to open the release
page in your default browser. See [Services](Services) for details.

---

## Uninstalling

1. Unmount any active volumes (press a key in the console window, or press `Ctrl+C`).
2. Portable builds: delete the application folder. Debian/Ubuntu: `sudo apt remove simplexisodrive`.
   Fedora/RHEL: `sudo dnf remove simplexisodrive`.
3. Optionally delete the per-user data directory (`%LOCALAPPDATA%\SimpleXisoDrive`,
   `~/.local/share/SimpleXisoDrive`, or `~/Library/Application Support/SimpleXisoDrive`) to remove
   logs and local error reports.
4. Windows only: uninstall Dokan through **Windows Settings > Apps** if no other software uses it.
   The Linux FUSE packages and macFUSE are usually left installed because other software uses them.

No configuration is stored; the only files outside the application/package are logs, local error
reports and temporary files used by the .NET runtime.

---

## Verifying a healthy installation

| Check | Expected result |
| --- | --- |
| `SimpleXisoDrive.exe` with no arguments (Windows) | Usage text is printed, exit code 1 |
| `SimpleXisoDrive --help` (Linux/macOS) | Usage text is printed, exit code 0 |
| `%SystemRoot%\System32\dokan2.dll` exists (Windows) | Dokan runtime is present; its file version is 2.1.0.1000 or newer |
| `%SystemRoot%\System32\drivers\dokan2.sys` exists (Windows) | Dokan driver is present (warning otherwise) |
| `ls -l /dev/fuse` (Linux) | The FUSE kernel device exists |
| `command -v fusermount3` (Linux) | The FUSE tools are on `PATH` |
| A test mount | The volume appears in the file manager as `XBOX_ISO` (ISO/CHD/GOD) or `XBOX_ZAR` (ZArchive) |

If a check fails, see [Troubleshooting](Troubleshooting).
