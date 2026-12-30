# CILR

[![Build](https://github.com/wccomps/cilr/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/wccomps/cilr/actions/workflows/build.yml?query=branch%3Amain)

CILR is a live response collection tool. It is a fork of CyLR by Alan Orlikoski and Jason Yegge.

## Please Read

[Open Letter to the users of Skadi, CyLR, and CDQR](https://docs.google.com/document/d/1L6CBvFd7d1Qf4IxSJSdkKMTdbBuWzSzUM3u_h5ZCegY/edit?usp=sharing)

## Original Work

* [OSDFCON 2017](http://www.osdfcon.org/presentations/2017/Asif-Matadar_Rapid-Incident-Response.pdf)
  Slides: Walk-through different techniques that are required to provide
  forensics results for Windows and *nix environments (Including CyLR and CDQR)
* [CyLR GitHub Repo](https://github.com/orlikoski/CyLR)


## What is CILR

CILR collects forensic artifacts from Windows, Linux and macOS hosts quickly,
securely and with minimal impact to the host.

The main features are:

* Quick collection of key artifacts by default, including credentials.
* Raw NTFS reads on Windows, which do not use the Windows API. This collects
  in-use files, system files, hidden files and alternate data streams.
* Custom targets using static, glob and regular expression patterns.
* Collection into a zip, tar or tar.gz archive. Zip archives can be encrypted
  with AES-256.
* Upload to an SFTP server or S3 bucket.
* A custom configuration, including where to upload to, can be bundled into a
  single executable.

Self contained executables are built for:

* Windows x86, x64 and arm64
* Linux x64 and arm64, and x64 with musl (such as AlpineLinux)
* macOS x64 and arm64

## Requirements

Administrative rights on the target, such as root, sudo or administrator. Some
Windows files can only be read as SYSTEM so you may have to elevate using `psexec` or
similar tools to get a complete capture. 

macOS prompts for access to sensitive locations per application. To avoid this,
give CILR and its parent process, such as Terminal and Full Disk Access in System
Settings. With recent trends (updates) more and more files are inaccessible on a live system,
offline access may be required due to file protections in macOS.

The host must be [supported by .NET 10](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md).

## Options

```text
cilr [Options]... [Files]...
```

Use `cilr --help` for the full descriptions, or `cilr --help <option>` for one.

### Collection

| Option | Description |
| --- | --- |
| `-c <file>` | Collect only the paths in this [path file](#custom-collection-paths) |
| `-d <file>` | Collect the paths in this path file, and the defaults |
| `--max-size <megabytes>` | Skip larger files and log a warning. Defaults to 5120, 0 is no limit |
| `--usnjrnl` | Collect `$UsnJrnl` |
| `--installer` | Collect `%SYSTEMROOT%\Installer`, which can be many gigabytes |
| `--force-native` | Use the native file system instead of raw NTFS reads. Always used on Linux and macOS |
| `--dry-run` | Collect without writing or sending an archive |
| `--bundle <file>` | Write a copy of CILR with an embedded configuration file for distribution |

### Archive and log

| Option | Description |
| --- | --- |
| `-od <directory>` | Directory to create the archive in. Defaults to the current one |
| `-of <name>` | Name of the archive. Defaults to the name of the host |
| `--format <format>` | `zip`, `tar` or `tar.gz`. Defaults to the extension given with `-of`, or else zip |
| `-zp <password>` | Encrypt the zip file with AES-256 |
| `--legacy-zip` | Encrypt with the weak ZipCrypto instead, for tools such as Windows Explorer |
| `-zl <0-9>` | Compression level. Defaults to 3 |
| `-l <file>` | Log file. Defaults to `cilr.log` |
| `-q` | Disable logging to the console and file |
| `-v` | Show more in the console |

### SFTP

| Option | Description |
| --- | --- |
| `-s <host>:<port>` | Server to upload to. The port defaults to 22 |
| `-u <name>` | Username |
| `-p <password>` | Password |
| `-pf <file>` | Read the password from the first line of a file |
| `-k <file>` | SSH private key, instead of or in addition to a password |
| `-kp <passphrase>` | Passphrase of the private key |
| `-kc <file>` | OpenSSH certificate for the private key |
| `-hk <fingerprint>` | Only upload to a server with this host key, as shown by `ssh-keygen -l` |
| `-os <directory>` | Directory on the server |
| `--legacy-ssh` | Allow legacy key exchange (such as OpenSSH before 9.0) |
| `--no-cleanup` | Keep the local archive after uploading it to SFTP or S3 |

### S3

| Option | Description |
| --- | --- |
| `--s3-bucket <name>` | Bucket to upload to |
| `--s3-prefix <prefix>` | Folder within the bucket |
| `--s3-region <region>` | AWS region. Defaults to the AWS environment or profile |
| `--s3-endpoint <url>` | S3 compatible server to use instead of AWS |
| `--s3-access-key <id>` | Access key ID. Without it CILR uses AWS environment variables and IAM if possible |
| `--s3-secret-key <key>` | Secret access key |
| `--s3-session-token <token>` | Session token, for temporary credentials |
 
### Exit code

The exit code is 1 if the options are invalid, a volume could not be read or the
upload failed. Single files that cannot be read are logged and skipped.

## Default Collection Paths

All paths are case-insensitive. See
[CollectionPaths.cs](CyLR/src/CollectionPaths.cs) for the exact patterns.

## Examples

These use `cilr`, which is `cilr.exe` on Windows and `./cilr` on Linux and macOS.

Collect the default paths into the current directory:

```text
cilr
```

Collect to another folder and filename:

```text
cilr -od data -of important-data.zip
```

Collect as tar.gz, with the USN journal and without files over 500 MB:

```text
cilr --format tar.gz --usnjrnl --max-size 500
```

Send to an SFTP server, using a key and checking the server's host key:

```text
cilr -s 192.0.2.10 -u username -k id_ed25519 -hk SHA256:<fingerprint>
```

Send to an S3 bucket:

```text
cilr --s3-bucket evidence --s3-prefix case1 --s3-region us-east-1
```

Collect custom paths only, or in addition to the default paths:

```text
cilr -c custom.txt
cilr -d custom.txt
```

## Custom collection paths

The path file given with `-c` or `-d` has one entry per line. Each has a type and
a value, separated by a **tab**. Lines starting with `#` are ignored.

```text
# Collect a folder, and files by name
glob	C:\Extra\**
glob	**\malware.exe
static	C:\Windows\System32\config\SAM
```

* All paths are case-insensitive.
* Use `\` in paths for Windows, and `/` for macOS and Linux.
* Values can contain spaces.

[CUSTOM_PATH_TEMPLATE.txt](CUSTOM_PATH_TEMPLATE.txt) describes the format in full.
The types are:

* static
  * A specific file at a known path. This is the fastest type.
  * Example: `static	C:\Windows\System32\config\SAM`
* glob
  * Basic patterns, most commonly used to collect the contents of a folder.
    Slower than static, but faster than regex.
  * Example: `glob	C:\Users\*\ntuser.dat` collects this file from each user.
  * Example: `glob	C:\**\malware.exe` collects files with this name in any folder.
  * Example: `glob	/home/*/.{bash,zsh}_history` collects either file. Braces can
    also be nested or have an empty alternative.
  * More details at [github.com/dazinator/DotNet.Glob](https://github.com/dazinator/DotNet.Glob)
* regex
  * .NET regular expressions, matched against any part of the path.
  * Example: `regex	^C:\\[0-9]+\.exe$` collects executables with a numeric name in
    the root of the `C:\` drive.
* force
  * Same as static, but attempts collection even if the file was not found while
    listing files. Useful for alternate data streams and special files. Ignores
    `--max-size`.
  * Example: `force	C:\$Extend\$UsnJrnl:$J`
* option
  * Sets a command line option, except for `-c`, `-d`, `--bundle` and `--help`.
  * Example: `option	--max-size	2048`
  * Example: `option	--usnjrnl`

Options on the command line override those in the bundle/configuration file


## Bundles

`--bundle` writes a copy of CILR with embedded configuration.

```text
option	-s	collect.circuscomp.net:22
option	-u	collector
option	-k	collector_key
option	-hk	SHA256:<fingerprint>
glob	C:\Extra\**
```

This creates `cilr-event.exe`, which collects the default paths and `C:\Extra`,
and uploads them to the server:

```text
cilr.exe -d event.txt --bundle cilr-event.exe
```

Bundles are made from the running executable on hand. 

## Building

With Docker, this tests and builds every platform into `artifacts`:

```text
./scripts/docker-build.sh
```

Without Docker, install the .NET 10 SDK and run these in order to build for the
current platform:

1. Linux/macOS: `./scripts/test.sh` or Windows: `.\scripts\test_win.ps1`
1. Linux/macOS: `./scripts/build.sh` or Windows: `.\scripts\build_win.ps1`
1. Linux/macOS: `./scripts/package.sh` or Windows: `.\scripts\package_win.ps1`

## AUTHORS

* [Jason Yegge](https://github.com/Lansatac)
* [Alan Orlikoski](https://github.com/rough007)
