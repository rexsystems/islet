# Plan: Islet pe toate sistemele și pe Android

Acum există doar varianta de Windows (C# și WPF). WPF nu rulează în altă parte, deci pentru restul sistemelor codul se rescrie, nu se portează.

## Ce recomand

- **Desktop (Windows, Linux, macOS):** Rust + Tauri 2, ca la Tarn. Un singur cod de interfață, cu o bucată nativă mică pe fiecare sistem pentru fereastră, muzică și sunet.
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

## Etape

1. - [ ] Schelet Tauri 2: fereastră transparentă sus în centru, închidere automată, stilul negru.
2. - [ ] Linux: MPRIS, volum, timer, clipboard. Testat pe KDE, apoi Hyprland.
3. - [ ] Windows în Tauri: media controls, volum, sticlă. Când e la egalitate cu varianta C#, o înlocuiește.
4. - [ ] Android: overlay, muzică din notificări, versuri, timer. Fără istoric de clipboard.
5. - [ ] macOS: poziționare la notch și muzică prin integrare cu Tarn.
6. - [ ] CI care construiește pachete pentru toate, ca la Tarn.

## Integrări de îmbunătățit

- **Tarn:** un token fix pentru telecomandă (sau un canal local dedicat), ca să nu mai fie nevoie de reconectare după fiecare repornire.
- **Azalea:** un link de tip `azalea://connect/<id>`, ca un click în Islet să deschidă direct sesiunea SSH.
