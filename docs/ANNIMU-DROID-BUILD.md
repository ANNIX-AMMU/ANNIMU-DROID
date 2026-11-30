# ANNIMU-DROID builds

This repository is the ANNIMU-DROID community fork of Waydroid. Upstream licensing and credits remain in LICENSE and the source files.

The Build ANNIMU-DROID Debian package workflow runs on main pushes, pull requests to main, and manual dispatch. It builds on Ubuntu 24.04 and uploads a 30-day artifact containing the Debian package, SHA256SUMS, package contents, and source commit. Download the artifact from the completed run in the repository Actions tab and extract the ZIP before installing.

The Debian package, command, D-Bus interfaces, and systemd service retain their upstream `waydroid` names for compatibility. The fork package version includes `+annimu.<run>.<attempt>`. It replaces the installed Waydroid host package and is not intended for parallel installation.

## Install

On a supported Debian/Ubuntu system with Waydroid runtime dependencies available:

```sh
sha256sum -c SHA256SUMS
sudo apt install ./waydroid_*_all.deb
```

The package is architecture-independent Python host software. This does not mean Android images are architecture-independent. A matching Android system/vendor image, compatible kernel with Binder support, LXC, and a suitable graphical session are still required. Runtime dependency `python3-gbinder` may require the official Waydroid package repository on your distribution.

Android images are downloaded separately during initialization. This build does not create Android 17 images or bundle Google apps. CI verifies packaging and Python syntax; a physical Linux host is required to test Android boot and graphics.

## Local package build

```sh
sudo apt update
sudo apt install build-essential debhelper dh-python dh-apparmor devscripts dpkg-dev
dpkg-buildpackage --build=binary --no-sign
```

Packages are written to the parent directory. GitHub artifacts are build downloads, not published GitHub Releases.
