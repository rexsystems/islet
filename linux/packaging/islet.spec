# Packages the binary and files staged by package.sh; nothing is compiled here.
Name:           islet
Version:        @VERSION@
Release:        1%{?dist}
Summary:        A small island for the top of your screen
License:        AGPL-3.0-only
URL:            https://github.com/rexsystems/islet
Recommends:     pipewire-pulseaudio
Recommends:     xdg-desktop-portal

%global debug_package %{nil}
%global __strip /bin/true

%description
Now playing from any MPRIS player, synced lyrics, a timer, clipboard history,
and shortcuts into Tarn and Azalea.

%install
mkdir -p %{buildroot}
cp -a %{stage}/usr %{buildroot}/

%files
%{_bindir}/islet
%{_datadir}/applications/me.rexsystems.Islet.desktop
%{_datadir}/icons/hicolor/scalable/apps/me.rexsystems.Islet.svg
%{_datadir}/metainfo/me.rexsystems.Islet.metainfo.xml
%{_datadir}/plasma/plasmoids/me.rexsystems.islet
%{_docdir}/islet/README.md
