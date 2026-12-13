# Plan: Islet pe toate sistemele și pe Android

Acum există doar varianta de Windows (C# și WPF). WPF nu rulează în altă parte, deci pentru restul sistemelor codul se rescrie, nu se portează.

## Ce recomand

- **Desktop (Windows, Linux, macOS):** Rust, cu o bucată nativă mică pe fiecare sistem pentru fereastră, muzică și sunet. Interfața poate fi Tauri 2 (ca la Tarn) sau GPUI (spre care se mută Azalea și Tarn). Înainte de GPUI trebuie verificat că știe fereastră de tip layer-shell pe Wayland.
- **Android:** aplicație separată în Kotlin. Insula peste alte aplicații trebuie desenată nativ, un WebView Tauri nu e potrivit pentru asta.
- **Comun între ele:** dimensiunile, culorile, constantele de arc ale animațiilor, iconițele (ca path SVG, deja în `Icons.cs`), cheile de setări și regulile pentru versuri (`Services.cs`).
- Varianta de Windows de acum rămâne cea folosită până când cea nouă face tot ce face ea.

## Ce se poate pe fiecare sistem

| Funcție | Windows | Linux | macOS | Android |
| --- | --- | --- | --- | --- |
| Muzica din alte aplicații | gata (media controls) | MPRIS prin D-Bus | restricționat de Apple pe versiunile noi; prin Tarn direct | `MediaSessionManager`, cere acces la notificări |
| Insulă deasupra ecranului | gata | X11 da; Wayland doar cu layer-shell (KDE, Sway, Hyprland), nu pe GNOME | `NSPanel` lângă notch | permisiunea "afișare peste alte aplicații" și un serviciu în fundal |
| Sticlă cu ce e în spate | gata (captură de ecran) | depinde de compozitor; altfel negru | efect nativ de sticlă | blur de fereastră doar pe unele telefoane Android 12+; altfel translucid sau negru |
| Istoric clipboard | gata | da pe X11, limitat pe Wayland | da | **nu**: de la Android 10 o aplicație din fundal nu poate citi clipboardul |
| Volum | gata | PipeWire sau PulseAudio | CoreAudio | `AudioManager` |
| Pornire la login | gata | fișier autostart | Login Items | repornire după boot |

iPhone nu permite ferestre peste alte aplicații. Acolo se poate doar un Live Activity în Dynamic Island, cu funcții mult mai puține.

## Idei pentru Linux

1. Muzica: MPRIS prin D-Bus (crate `zbus`). Tarn publică deja MPRIS, deci merge din prima.
2. Fereastra: `wlr-layer-shell` pe KDE, Hyprland și Sway; fereastră override-redirect pe X11; pe GNOME o extensie GNOME Shell.
3. Sticla: blur făcut de compozitor (KDE, Hyprland) în loc de captură de ecran. Mai ieftin și mereu live.
4. Volum și egalizator: PipeWire sau PulseAudio.
5. Modul "în taskbar": modul pentru Waybar și plasmoid pentru KDE.
6. Scurtătură globală: portalul XDG GlobalShortcuts.
7. Clipboard: protocolul data-control pe wlroots și KDE, selecțiile X11 în rest.
8. Pornire la login: fișier în `~/.config/autostart`.
9. Azalea: comandă `connect <id>` pe socket-ul de instanță unică pe care îl are deja. Ar înlocui și tastarea simulată de pe Windows.
10. Pachete: AppImage, rpm și deb, ca la Tarn.

## Etape

1. - [x] Schelet: GPUI (ca Tarn și Azalea), nu Tauri. GPUI are layer-shell pe Wayland (`gpui-pre` 0.3.16). Codul e în `linux/`.
2. - [x] Linux: MPRIS, volum, egalizator, timer, clipboard, versuri, Tarn, Azalea, setări, plasmoid KDE, modul Waybar, pachete. Testat pe KDE Plasma 6.8; Hyprland și GNOME încă nu.
3. - [ ] Windows în Tauri: media controls, volum, sticlă. Când e la egalitate cu varianta C#, o înlocuiește.
4. - [ ] Android: overlay, muzică din notificări, versuri, timer. Fără istoric de clipboard.
5. - [ ] macOS: poziționare la notch și muzică prin integrare cu Tarn.
6. - [ ] CI care construiește pachete pentru toate, ca la Tarn.

## Integrări de îmbunătățit

- [x] **Tarn:** tokenul telecomenzii rămâne același după repornire; „Link nou” îl schimbă.
- [x] **Azalea:** `connect <id>` pe socket-ul / portul de instanță unică, în loc de link `azalea://`.
