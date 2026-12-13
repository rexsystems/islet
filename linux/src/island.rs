//! The island: a pill at the top of the screen that springs open on hover into now playing,
//! lyrics, a timer, clipboard history and shortcuts into Tarn and Azalea.
//!
//! The layer-shell window is always exactly the island's size, so the compositor's blur, the
//! input region and the rounded shape follow the spring as it moves.

use std::cell::Cell;
use std::rc::Rc;
use std::sync::atomic::Ordering;
use std::sync::mpsc::Sender;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use futures::channel::mpsc::UnboundedReceiver;
use futures::StreamExt;
use gpui::{
    div, img, prelude::*, px, size, svg, Animation, AnimationExt, App, ClickEvent, Context, Corners,
    Div, FocusHandle, FontWeight, KeyDownEvent, MouseButton, ObjectFit, Pixels, RenderImage, Rgba,
    SharedString, Stateful, Window, WindowBackgroundAppearance,
};
use serde_json::Value;

use crate::audio::{self, Audio, Control, Volume};
use crate::bus::{self, Request, Shared};
use crate::lyrics::{self, Candidate};
use crate::media::{self, Track};
use crate::prefs::{self, Prefs};
use crate::services::{self, vault, Azalea, Server, Tarn};
use crate::theme::*;
use crate::{clipboard, icons};

pub enum Msg {
    Media(media::Event),
    Volume(Volume),
    Clip(clipboard::Event),
    Bus(Request),
    Shortcut,
    ShortcutFailed(String),
    Tarn(Option<Value>),
    Lyrics { key: String, found: Option<Vec<Candidate>> },
    Hosts(Option<Vec<Server>>),
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Page {
    Main,
    Settings,
    Azalea,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Banner {
    None,
    Song,
    Volume,
}

#[derive(Clone, Debug, PartialEq)]
enum LyricState {
    Off,
    Looking,
    Unreachable,
    Missing,
    NoPosition,
    Ready,
}

enum Hosts {
    Idle,
    Asking,
    Failed,
    List(Vec<Server>),
}

pub struct Channels {
    pub media: Sender<media::Command>,
    pub copy: Sender<String>,
    pub audio: Audio,
    pub shared: Arc<Mutex<Shared>>,
}

pub struct Island {
    prefs: Prefs,
    note: String,
    focus: FocusHandle,

    // The spring. Sizes are in logical pixels.
    wide: f32,
    tall: f32,
    wide_speed: f32,
    tall_speed: f32,
    wide_goal: f32,
    tall_goal: f32,
    moving: bool,
    last_step: Option<Instant>,
    applied: (f32, f32, f32, bool),
    measured: Rc<Cell<f32>>,

    expanded: bool,
    page: Page,
    page_turn: usize,
    banner: Banner,
    banner_until: Option<Instant>,
    hold_until: Instant,
    last_over: Instant,
    hover_since: Option<Instant>,
    hovered: bool,

    track: Option<Track>,
    track_stamp: Instant,
    cover: Option<Arc<RenderImage>>,
    cover_color: Option<Rgba>,
    accent: Rgba,
    announced: Option<String>,
    song_turn: usize,

    lyric_key: String,
    lyric_state: LyricState,
    candidates: Vec<Candidate>,
    pick: usize,
    offset: f64,
    lyric_at: isize,
    lyric_now: String,
    lyric_next: String,
    lyric_turn: usize,
    pill_line: String,

    volume: Option<Volume>,
    hud_turn: usize,
    bars: [f32; 4],
    loudest: f32,

    timer_end: Option<Instant>,
    timer_done: bool,

    history: Vec<String>,
    clip_note: Option<String>,

    tarn: Option<Tarn>,
    tarn_state: Option<Option<Value>>,
    tarn_lyrics: Option<Candidate>,
    asking_tarn: bool,
    azalea: Option<Azalea>,
    hosts: Hosts,
    azalea_note: String,

    battery: Option<(u8, bool)>,
    channels: Channels,
    send: futures::channel::mpsc::UnboundedSender<Msg>,
    beats: u64,
    reopen: bool,
}

fn now() -> Instant {
    Instant::now()
}

impl Island {
    pub fn new(
        channels: Channels,
        send: futures::channel::mpsc::UnboundedSender<Msg>,
        inbox: UnboundedReceiver<Msg>,
        open_at_start: bool,
        cx: &mut Context<Self>,
    ) -> Self {
        let (prefs, note) = Prefs::load();
        let tarn = vault::load("tarn").and_then(|s| Tarn::from_link(&s));
        let azalea = vault::load("azalea").and_then(|s| Azalea::from_text(&s));

        cx.spawn(async move |this, cx| {
            let mut inbox = inbox;
            while let Some(msg) = inbox.next().await {
                if this.update(cx, |this, cx| this.handle(msg, cx)).is_err() {
                    break;
                }
            }
        })
        .detach();

        // About thirty times a second: the equalizer, lyrics, hover and the pop-ups.
        cx.spawn(async move |this, cx| loop {
            cx.background_executor().timer(Duration::from_millis(33)).await;
            if this.update(cx, |this, cx| this.pulse(cx)).is_err() {
                break;
            }
        })
        .detach();

        let start = now();
        let mut island = Island {
            prefs,
            note: note.unwrap_or_default(),
            focus: cx.focus_handle(),
            wide: SMALL,
            tall: BAR,
            wide_speed: 0.0,
            tall_speed: 0.0,
            wide_goal: SMALL,
            tall_goal: BAR,
            moving: false,
            last_step: None,
            applied: (0.0, 0.0, 0.0, false),
            measured: Rc::new(Cell::new(360.0)),
            expanded: false,
            page: Page::Main,
            page_turn: 0,
            banner: Banner::None,
            banner_until: None,
            hold_until: start,
            last_over: start,
            hover_since: None,
            hovered: false,
            track: None,
            track_stamp: start,
            cover: None,
            cover_color: None,
            accent: AMBER,
            announced: None,
            song_turn: 0,
            lyric_key: String::new(),
            lyric_state: LyricState::Off,
            candidates: Vec::new(),
            pick: 0,
            offset: 0.0,
            lyric_at: -2,
            lyric_now: String::new(),
            lyric_next: String::new(),
            lyric_turn: 0,
            pill_line: String::new(),
            volume: None,
            hud_turn: 0,
            bars: [3.0; 4],
            loudest: 0.02,
            timer_end: None,
            timer_done: false,
            history: Vec::new(),
            clip_note: None,
            tarn,
            tarn_state: None,
            tarn_lyrics: None,
            asking_tarn: false,
            azalea,
            hosts: Hosts::Idle,
            azalea_note: String::new(),
            battery: read_battery(),
            channels,
            send,
            beats: 0,
            reopen: false,
        };
        if open_at_start {
            island.open_for(3.0, cx);
        }
        island.publish();
        island
    }

    pub fn docked(&self) -> bool {
        self.prefs.in_taskbar
    }

    // ----- Messages from the other threads -----

    fn handle(&mut self, msg: Msg, cx: &mut Context<Self>) {
        match msg {
            Msg::Media(media::Event::Track(track, at)) => self.on_track(track, at, cx),
            Msg::Media(media::Event::Cover(cover)) => {
                match cover {
                    Some(c) => {
                        self.cover = Some(c.image);
                        self.cover_color = Some(c.color);
                    }
                    None => {
                        self.cover = None;
                        self.cover_color = None;
                    }
                }
                cx.notify();
            }
            Msg::Volume(v) => {
                let changed = self.volume.is_some_and(|old| (old.level - v.level).abs() > 0.004 || old.muted != v.muted);
                self.volume = Some(v);
                if changed {
                    self.hud_turn += 1;
                    self.show_banner(Banner::Volume, cx);
                }
                cx.notify();
            }
            Msg::Clip(clipboard::Event::Copied(text)) => {
                if !self.prefs.clipboard || services::looks_secret(&text) {
                    return;
                }
                if self.history.first() == Some(&text) {
                    return;
                }
                self.history.retain(|t| t != &text);
                self.history.insert(0, text);
                self.history.truncate(4);
                self.clip_note = None;
                cx.notify();
            }
            Msg::Clip(clipboard::Event::Unsupported) => {
                self.clip_note = Some("This desktop does not share the clipboard with other apps.".into());
                cx.notify();
            }
            Msg::Bus(Request::Toggle) | Msg::Shortcut => {
                if self.expanded {
                    self.expand(false, cx);
                } else {
                    self.open_for(6.0, cx);
                }
            }
            Msg::Bus(Request::Open) => self.open_for(6.0, cx),
            Msg::Bus(Request::Close) => self.expand(false, cx),
            Msg::Bus(Request::Quit) => cx.quit(),
            Msg::ShortcutFailed(text) => {
                if self.note.is_empty() {
                    self.note = text;
                }
                cx.notify();
            }
            Msg::Tarn(state) => {
                self.asking_tarn = false;
                self.tarn_state = Some(state);
                cx.notify();
            }
            Msg::Lyrics { key, found } => {
                if key != self.lyric_key {
                    return;
                }
                match found {
                    None => self.lyric_state = LyricState::Unreachable,
                    Some(mut list) => {
                        if let Some(own) = self.tarn_lyrics.take() {
                            list.insert(0, own);
                        }
                        let choice = lyrics::choices::get(&key);
                        self.offset = choice.offset;
                        self.pick = choice
                            .pick
                            .and_then(|id| list.iter().position(|c| c.id == id))
                            .unwrap_or(0);
                        self.candidates = list;
                        self.lyric_state = if self.candidates.is_empty() {
                            LyricState::Missing
                        } else if self.track.as_ref().is_some_and(|t| t.length <= 0.0) {
                            LyricState::NoPosition
                        } else {
                            LyricState::Ready
                        };
                    }
                }
                self.lyric_at = -2;
                self.show_lyric(String::new(), String::new(), String::new(), cx);
                cx.notify();
            }
            Msg::Hosts(found) => {
                self.hosts = match found {
                    None => Hosts::Failed,
                    Some(list) => Hosts::List(list),
                };
                self.azalea_note = match &self.hosts {
                    Hosts::Failed => "Azalea is not answering. Check that it is open and AI tools (MCP) is on.".into(),
                    Hosts::List(l) if l.is_empty() => "No servers saved in Azalea yet.".into(),
                    Hosts::List(l) if l.len() > 10 => format!("Showing 10 of {}. Click one to connect.", l.len()),
                    _ => "Click a server to connect in Azalea. Right-click copies the ssh command.".into(),
                };
                cx.notify();
            }
        }
    }

    fn on_track(&mut self, track: Option<Track>, at: Instant, cx: &mut Context<Self>) {
        let before = self.track.clone();
        self.track_stamp = at;
        let title = track.as_ref().map(|t| t.title.clone());
        if let Some(t) = &track {
            if self.announced.as_ref().is_some_and(|a| a != &t.title) && t.playing {
                self.song_turn += 1;
                self.track = track.clone();
                self.show_banner(Banner::Song, cx);
            }
            if self.announced.is_none() || t.playing {
                self.announced = title.clone();
            }
        } else if self.announced.is_none() {
            self.announced = Some(String::new());
        }
        self.track = track;
        self.channels.audio.want_levels.store(
            self.prefs.spectrum && self.track.as_ref().is_some_and(|t| t.playing),
            Ordering::Relaxed,
        );
        self.want_lyrics(cx);
        if before != self.track {
            self.publish();
            cx.notify();
        }
    }

    // ----- Opening and closing -----

    fn open_for(&mut self, seconds: f32, cx: &mut Context<Self>) {
        self.hold_until = now() + Duration::from_secs_f32(seconds);
        self.expand(true, cx);
    }

    fn expand(&mut self, open: bool, cx: &mut Context<Self>) {
        if open == self.expanded {
            return;
        }
        self.expanded = open;
        if open {
            self.clear_banner();
            self.page = Page::Main;
            // Debug builds only: open on another page, for screenshots.
            #[cfg(debug_assertions)]
            match std::env::var("ISLET_PAGE").as_deref() {
                Ok("settings") => self.page = Page::Settings,
                Ok("azalea") => {
                    self.page = Page::Azalea;
                    self.load_hosts();
                }
                _ => {}
            }
            self.poll_tarn();
        }
        let (w, h) = if open { (WIDE, self.open_height()) } else { (self.pill_width(), BAR) };
        self.move_to(w, h, cx);
        self.publish();
    }

    fn open_height(&self) -> f32 {
        BAR + self.measured.get()
    }

    fn pill_width(&self) -> f32 {
        if !self.pill_line.is_empty() && !self.docked() {
            LYRIC_PILL
        } else {
            SMALL
        }
    }

    fn move_to(&mut self, w: f32, h: f32, cx: &mut Context<Self>) {
        self.wide_goal = w;
        self.tall_goal = h;
        if !self.moving {
            self.moving = true;
            self.last_step = None;
        }
        cx.notify();
    }

    /// A damped spring: opening overshoots slightly, closing settles without bouncing.
    fn step(&mut self) {
        let t = now();
        let dt = self.last_step.map(|l| (t - l).as_secs_f32().min(1.0 / 20.0)).unwrap_or(1.0 / 60.0);
        self.last_step = Some(t);
        let growing = self.expanded || self.banner != Banner::None;
        let (k, d) = if growing { (300.0, 25.0) } else { (340.0, 35.0) };
        for _ in 0..4 {
            self.wide_speed += (k * (self.wide_goal - self.wide) - d * self.wide_speed) * dt / 4.0;
            self.tall_speed += (k * (self.tall_goal - self.tall) - d * self.tall_speed) * dt / 4.0;
            self.wide += self.wide_speed * dt / 4.0;
            self.tall += self.tall_speed * dt / 4.0;
        }
        let settled = (self.wide - self.wide_goal).abs() + (self.tall - self.tall_goal).abs() < 0.5
            && self.wide_speed.abs() + self.tall_speed.abs() < 8.0;
        if settled {
            self.wide = self.wide_goal;
            self.tall = self.tall_goal;
            self.wide_speed = 0.0;
            self.tall_speed = 0.0;
            self.moving = false;
            self.last_step = None;
        }
    }

    fn show_banner(&mut self, kind: Banner, cx: &mut Context<Self>) {
        if self.expanded
            || (kind == Banner::Song && !self.prefs.song_popup)
            || (kind == Banner::Volume && !self.prefs.volume_popup)
        {
            return;
        }
        self.banner = kind;
        self.banner_until = Some(now() + Duration::from_millis(if kind == Banner::Song { 3000 } else { 1400 }));
        let (w, h) = if kind == Banner::Song { (400.0, 76.0) } else { (320.0, BAR) };
        self.move_to(w, h, cx);
    }

    fn clear_banner(&mut self) {
        self.banner = Banner::None;
        self.banner_until = None;
    }

    // ----- The pulse -----

    fn pulse(&mut self, cx: &mut Context<Self>) {
        self.beats += 1;
        let mut dirty = false;
        let t = now();

        // Hover: open after a short pause on the pill, close a moment after the pointer leaves.
        // `hover_since` is set by the root element's hover listener.
        if !self.expanded {
            if let Some(since) = self.hover_since {
                if t - since > Duration::from_millis(90) && self.banner == Banner::None {
                    self.hover_since = None;
                    self.expand(true, cx);
                }
            }
        }

        if let Some(until) = self.banner_until {
            if t > until {
                self.clear_banner();
                let w = self.pill_width();
                self.move_to(w, BAR, cx);
            }
        }

        // The equalizer: real frequency bands when the sound can be read, otherwise a gentle sway.
        let playing = self.track.as_ref().is_some_and(|tr| tr.playing);
        let levels = self.channels.audio.levels.lock().map(|l| l.clone()).unwrap_or_default();
        let live = levels.at.is_some_and(|a| t - a < Duration::from_millis(400));
        let time = self.beats as f32 * 0.033;
        for (i, bar) in self.bars.iter_mut().enumerate() {
            let target = if !playing {
                3.0
            } else if live {
                // Four groups of four bands: bass, low mids, high mids, treble.
                let group = &levels.bands[i * 4..i * 4 + 4];
                let energy = group.iter().cloned().fold(0.0f32, f32::max);
                3.0 + 11.0 * energy.powf(1.6)
            } else {
                3.0 + 11.0 * 0.5 * (0.55 + 0.45 * (time * (5.0 + i as f32 * 2.3) + i as f32).sin().abs())
            };
            let next = if target > *bar { target } else { *bar * 0.75 + target * 0.25 };
            if (next - *bar).abs() > 0.05 {
                dirty = true;
            }
            *bar = next;
        }
        if live {
            self.loudest = self.loudest.max(levels.peak).max(0.02) * 0.999;
        }

        // The accent fades towards the cover colour.
        let target = if self.prefs.cover_color { self.cover_color.unwrap_or(AMBER) } else { AMBER };
        if self.accent != target {
            let next = mix(self.accent, target, 0.12);
            let close = (next.r - target.r).abs() + (next.g - target.g).abs() + (next.b - target.b).abs() < 0.01;
            self.accent = if close { target } else { next };
            dirty = true;
            if close {
                self.publish();
            }
        }

        if self.follow_lyrics(cx) {
            dirty = true;
        }

        if self.beats.is_multiple_of(15) {
            // Twice a second: the clock, the timer and the battery.
            if let Some(end) = self.timer_end {
                if t >= end {
                    self.timer_end = None;
                    self.timer_done = true;
                    chime();
                    self.open_for(6.0, cx);
                }
            }
            if self.beats.is_multiple_of(60) {
                self.battery = read_battery();
            }
            if self.expanded && self.beats % 60 == 30 {
                self.poll_tarn();
            }
            self.publish();
            dirty = true;
        }

        if self.expanded {
            if self.hovered {
                self.last_over = t;
                self.hold_until = t;
            } else if t > self.hold_until && t - self.last_over > Duration::from_millis(400) {
                self.expand(false, cx);
            }
        }

        if dirty {
            cx.notify();
        }
    }

    // ----- Lyrics -----

    fn want_lyrics(&mut self, cx: &mut Context<Self>) {
        let wanted = self.prefs.lyrics && self.track.is_some();
        let key = match (&self.track, wanted) {
            (Some(t), true) => format!("{}|{}", t.artist, t.title),
            _ => String::new(),
        };
        if key == self.lyric_key {
            return;
        }
        self.lyric_key = key.clone();
        self.candidates.clear();
        self.pick = 0;
        self.offset = 0.0;
        self.lyric_at = -2;
        self.lyric_state = if wanted { LyricState::Looking } else { LyricState::Off };
        self.show_lyric(String::new(), String::new(), String::new(), cx);
        if !wanted {
            return;
        }
        let track = self.track.clone().unwrap();
        let tarn = self.tarn.clone().filter(|_| track.is_tarn());
        let send = self.send.clone();
        std::thread::spawn(move || {
            // Tarn has the lyrics YouTube Music shows; lrclib fills in the alternatives.
            let own = tarn.and_then(|t| t.lyrics()).and_then(|v| lyrics::from_tarn(&v));
            let mut found = lyrics::find(&track.artist, &track.title, &track.album, track.length);
            if let Some(own) = own {
                found.get_or_insert_with(Vec::new).insert(0, own);
            }
            let _ = send.unbounded_send(Msg::Lyrics { key, found });
        });
    }

    fn current_lines(&self) -> Option<&[lyrics::Line]> {
        if self.lyric_state != LyricState::Ready {
            return None;
        }
        self.candidates.get(self.pick).map(|c| c.lines.as_slice())
    }

    /// Moves to the line for the current position. True when the line changed.
    fn follow_lyrics(&mut self, cx: &mut Context<Self>) -> bool {
        let Some(track) = self.track.clone() else { return false };
        if track.length <= 0.0 {
            return false;
        }
        let elapsed = if track.playing { (now() - self.track_stamp).as_secs_f64() } else { 0.0 };
        let at = track.position + elapsed + 0.2 - self.offset;
        let (index, now_line, next, pill) = {
            let Some(lines) = self.current_lines() else { return false };
            let index = lines.iter().rposition(|l| l.at <= at).map(|i| i as isize).unwrap_or(-1);
            if index == self.lyric_at {
                return false;
            }
            let now_line = if index < 0 || lines[index as usize].text.is_empty() {
                "…".to_string()
            } else {
                lines[index as usize].text.clone()
            };
            let next = lines.get((index + 1) as usize).map(|l| l.text.clone()).unwrap_or_default();
            let pill = if index >= 0 && track.playing { lines[index as usize].text.clone() } else { String::new() };
            (index, now_line, next, pill)
        };
        self.lyric_at = index;
        self.show_lyric(now_line, next, pill, cx);
        true
    }

    fn show_lyric(&mut self, now_line: String, next: String, pill: String, cx: &mut Context<Self>) {
        if now_line != self.lyric_now || next != self.lyric_next {
            self.lyric_turn += 1;
        }
        self.lyric_now = now_line;
        self.lyric_next = next;
        let shown = if self.prefs.lyrics_in_pill { pill } else { String::new() };
        if shown == self.pill_line {
            return;
        }
        self.pill_line = shown;
        self.publish();
        if !self.expanded && self.banner == Banner::None && (self.wide_goal - self.pill_width()).abs() > 1.0 {
            let w = self.pill_width();
            self.move_to(w, BAR, cx);
        }
    }

    fn lyric_status(&self) -> Option<&'static str> {
        match self.lyric_state {
            LyricState::Off => None,
            LyricState::Looking => Some("Looking for lyrics"),
            LyricState::Unreachable => Some("Could not reach lrclib.net"),
            LyricState::Missing => Some("No synced lyrics for this song"),
            LyricState::NoPosition => Some("This player does not report its position"),
            LyricState::Ready => None,
        }
    }

    fn nudge_lyrics(&mut self, by: f64, cx: &mut Context<Self>) {
        self.offset = ((self.offset + by) * 10.0).round() / 10.0;
        self.save_lyric_choice();
        self.lyric_at = -2;
        cx.notify();
    }

    fn next_lyrics(&mut self, cx: &mut Context<Self>) {
        if self.candidates.len() < 2 {
            return;
        }
        self.pick = (self.pick + 1) % self.candidates.len();
        self.save_lyric_choice();
        self.lyric_at = -2;
        cx.notify();
    }

    fn save_lyric_choice(&self) {
        let pick = if self.pick == 0 { None } else { self.candidates.get(self.pick).map(|c| c.id.clone()) };
        lyrics::choices::set(&self.lyric_key, lyrics::choices::Choice { offset: self.offset, pick });
    }

    // ----- What the closed pill says, and what the plasmoid and Waybar read -----

    fn timer_left(&self) -> Option<String> {
        let end = self.timer_end?;
        let left = end.saturating_duration_since(now()).as_secs_f64().ceil() as u64;
        Some(format!("{:02}:{:02}", left / 60, left % 60))
    }

    fn headline(&self) -> String {
        if let Some(left) = self.timer_left() {
            return format!("Timer {left}");
        }
        if !self.pill_line.is_empty() && !self.expanded {
            return self.pill_line.clone();
        }
        self.track.as_ref().map(|t| t.title.clone()).unwrap_or_else(|| "Islet".into())
    }

    fn publish(&self) {
        let shared = Shared {
            line: self.headline(),
            title: self.track.as_ref().map(|t| t.title.clone()).unwrap_or_default(),
            artist: self.track.as_ref().map(|t| t.artist.clone()).unwrap_or_default(),
            playing: self.track.as_ref().is_some_and(|t| t.playing),
            accent: format!(
                "#{:02x}{:02x}{:02x}",
                (self.accent.r * 255.0) as u8,
                (self.accent.g * 255.0) as u8,
                (self.accent.b * 255.0) as u8
            ),
        };
        if let Ok(mut s) = self.channels.shared.lock() {
            *s = shared;
        }
    }

    // ----- Tarn and Azalea -----

    fn poll_tarn(&mut self) {
        let Some(tarn) = self.tarn.clone() else {
            self.tarn_state = None;
            return;
        };
        if self.asking_tarn {
            return;
        }
        self.asking_tarn = true;
        let send = self.send.clone();
        std::thread::spawn(move || {
            let _ = send.unbounded_send(Msg::Tarn(tarn.state()));
        });
    }

    fn tell_tarn(&mut self, command: &'static str) {
        let Some(tarn) = self.tarn.clone() else { return };
        let send = self.send.clone();
        std::thread::spawn(move || {
            tarn.command(command);
            std::thread::sleep(Duration::from_millis(250));
            let _ = send.unbounded_send(Msg::Tarn(tarn.state()));
        });
    }

    fn load_hosts(&mut self) {
        let Some(azalea) = self.azalea.clone() else {
            self.hosts = Hosts::Idle;
            self.azalea_note = "Not connected. In Azalea turn on AI tools (MCP), copy the setup command, then press Connect in Islet's settings.".into();
            return;
        };
        self.hosts = Hosts::Asking;
        self.azalea_note = "Asking Azalea for your servers".into();
        let send = self.send.clone();
        std::thread::spawn(move || {
            let _ = send.unbounded_send(Msg::Hosts(azalea.hosts()));
        });
    }

    fn connect_host(&mut self, host: &Server) {
        let line = format!("connect {}", host.id);
        let id_ok = !host.id.is_empty() && host.id.chars().all(|c| c.is_ascii_alphanumeric() || c == '-' || c == '_');
        if id_ok && services::tell_azalea(&line) {
            self.azalea_note = format!("Opening {} in Azalea.", host.name);
        } else if launch(&["azalea"]) {
            self.azalea_note = "Starting Azalea. Click the server again once it is open.".into();
        } else {
            self.azalea_note = "Azalea is not running, and it was not found to start it.".into();
        }
    }

    fn copy_ssh(&mut self, host: &Server) {
        match services::ssh_command(host) {
            Some(cmd) => {
                let _ = self.channels.copy.send(cmd);
                self.azalea_note = "Copied. Paste it into a terminal.".into();
            }
            None => self.azalea_note = "This server has unusual characters in its name or user, so no command was copied.".into(),
        }
    }

    /// Reads the connection text the user copied from Tarn or Azalea.
    fn connect(&mut self, is_tarn: bool) -> String {
        let text = self.history.first().cloned().unwrap_or_default();
        if is_tarn {
            let Some(link) = Tarn::from_link(&text) else {
                return "In Tarn turn on the phone remote, copy its link, then press Connect.".into();
            };
            if !vault::save("tarn", Some(&link.saved)) {
                return "Could not save the Tarn link.".into();
            }
            self.tarn = Some(link);
            self.poll_tarn();
        } else {
            let Some(link) = Azalea::from_text(&text) else {
                return "In Azalea open Settings, AI tools (MCP), copy the setup command, then press Connect.".into();
            };
            if !vault::save("azalea", Some(&link.saved)) {
                return "Could not save the Azalea connection.".into();
            }
            self.azalea = Some(link);
        }
        self.history.retain(|t| t != &text);
        String::new()
    }

    fn disconnect(&mut self, is_tarn: bool) {
        vault::save(if is_tarn { "tarn" } else { "azalea" }, None);
        if is_tarn {
            self.tarn = None;
            self.tarn_state = None;
        } else {
            self.azalea = None;
        }
    }

    fn apply_prefs(&mut self, cx: &mut Context<Self>) {
        if !self.prefs.clipboard {
            self.history.clear();
        }
        self.lyric_key = "?".into(); // search again, or clear the lines
        if !self.prefs.lyrics || !self.prefs.lyrics_in_pill {
            self.show_lyric(String::new(), String::new(), String::new(), cx);
        }
        self.want_lyrics(cx);
        if let Err(e) = self.prefs.save() {
            self.note = e;
        } else {
            self.note.clear();
        }
        self.channels
            .audio
            .want_levels
            .store(self.prefs.spectrum && self.track.as_ref().is_some_and(|t| t.playing), Ordering::Relaxed);
        cx.notify();
    }

    fn go_to(&mut self, page: Page, cx: &mut Context<Self>) {
        if !self.expanded {
            return;
        }
        self.page = page;
        self.page_turn += 1;
        if page == Page::Azalea {
            self.load_hosts();
        }
        cx.notify();
    }
}

// ----- Drawing -----

/// GPUI colours an SVG from its own text colour only, so every icon gets one here.
fn icon(name: &str, glyph: f32) -> gpui::Svg {
    svg().path(icons::path(name)).size(px(glyph)).flex_none().text_color(ink())
}

fn text(s: impl Into<SharedString>, size: f32, color: Rgba) -> Div {
    div().text_size(px(size)).text_color(color).child(s.into())
}

fn clock() -> String {
    unsafe {
        let mut t: libc::time_t = 0;
        libc::time(&mut t);
        let mut tm: libc::tm = std::mem::zeroed();
        libc::localtime_r(&t, &mut tm);
        format!("{:02}:{:02}", tm.tm_hour, tm.tm_min)
    }
}

fn stamp(seconds: f64) -> String {
    let s = seconds.max(0.0) as u64;
    if s >= 3600 {
        format!("{}:{:02}:{:02}", s / 3600, (s / 60) % 60, s % 60)
    } else {
        format!("{}:{:02}", s / 60, s % 60)
    }
}

/// The first battery that powers the computer itself. Mice and headsets report "Device" scope.
fn read_battery() -> Option<(u8, bool)> {
    let dir = std::fs::read_dir("/sys/class/power_supply").ok()?;
    for entry in dir.flatten() {
        let p = entry.path();
        let read = |name: &str| std::fs::read_to_string(p.join(name)).map(|s| s.trim().to_string()).unwrap_or_default();
        if read("type") != "Battery" || read("scope") == "Device" || read("present") == "0" {
            continue;
        }
        let Ok(level) = read("capacity").parse::<u8>() else { continue };
        let status = read("status");
        return Some((level.min(100), status == "Charging" || status == "Full"));
    }
    None
}

fn chime() {
    for sound in [
        "/usr/share/sounds/freedesktop/stereo/complete.oga",
        "/usr/share/sounds/freedesktop/stereo/bell.oga",
        "/usr/share/sounds/ocean/stereo/completion-success.oga",
    ] {
        if std::path::Path::new(sound).exists() {
            let _ = std::process::Command::new("pw-play")
                .arg(sound)
                .spawn()
                .or_else(|_| std::process::Command::new("paplay").arg(sound).spawn());
            return;
        }
    }
}

/// Starts the first program from `names` found on PATH, detached from Islet.
pub fn launch(names: &[&str]) -> bool {
    for name in names {
        let Some(path) = find_program(name) else { continue };
        let mut command = std::process::Command::new(path);
        command.stdin(std::process::Stdio::null()).stdout(std::process::Stdio::null()).stderr(std::process::Stdio::null());
        if command.spawn().is_ok() {
            return true;
        }
    }
    false
}

pub fn find_program(name: &str) -> Option<std::path::PathBuf> {
    let path = std::env::var_os("PATH")?;
    std::env::split_paths(&path)
        .chain([dirs::home_dir()?.join(".local/bin")])
        .map(|d| d.join(name))
        .find(|p| p.is_file())
}

impl Render for Island {
    fn render(&mut self, window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        if std::mem::take(&mut self.reopen) {
            // A layer surface's edge is fixed when it is made, so the island moves to a new window.
            let docked = self.docked();
            self.applied = (0.0, 0.0, 0.0, false);
            cx.defer_in(window, move |_, window, cx| {
                let island = cx.entity();
                let options = crate::place::options(cx, docked);
                window.remove_window();
                cx.open_window(options, move |_, _| island).detach_and_log_err(cx);
            });
        }
        if self.moving {
            self.step();
            window.request_animation_frame();
        }
        // The open height follows the content; re-aim while open if it changed.
        if self.expanded && (self.tall_goal - self.open_height()).abs() > 0.5 {
            let h = self.open_height();
            self.move_to(WIDE, h, cx);
            window.request_animation_frame();
        }

        let w = self.wide.max(SMALL - 20.0);
        let h = self.tall.max(BAR - 4.0);
        let open_tall = self.open_height();
        let open = ((h - BAR) / (open_tall - BAR).max(1.0)).clamp(0.0, 1.0);
        let corner = (h / 2.0).min(if self.banner == Banner::Song {
            30.0
        } else {
            20.0 + if self.prefs.glass { 14.0 } else { 20.0 } * (open * 3.0).min(1.0)
        });
        let idle_docked = self.docked() && !self.expanded && self.banner == Banner::None && !self.moving;

        // The window follows the island; done after this frame, since resizing mid-layout is not allowed.
        let want = (w.round(), h.round(), corner, idle_docked);
        if want != self.applied {
            self.applied = want;
            let glass = self.prefs.glass;
            let docked = self.docked();
            cx.defer_in(window, move |_, window, cx| {
                if idle_docked {
                    window.resize(size(px(2.0), px(2.0)));
                    window.set_input_region(Some(&[]));
                } else {
                    window.resize(size(px(want.0), px(want.1)));
                    window.set_input_region(None);
                }
                let (rw, rh) = if idle_docked { (2.0, 2.0) } else { (want.0, want.1) };
                crate::place::recentre(window, cx, rw, rh, docked);
                window.set_client_corner_radii(Corners::all(px(corner)));
                window.set_background_appearance(if glass {
                    WindowBackgroundAppearance::Blurred
                } else {
                    WindowBackgroundAppearance::Transparent
                });
            });
        }

        self.hovered = window.is_window_hovered();

        let accent = self.accent;
        let tint = self.prefs.cover_color && self.cover_color.is_some();
        let fill = if self.prefs.glass {
            let base = if tint { mix(surface(), accent, 0.16) } else { surface() };
            // Without the compositor's blur (X11, XWayland) the glass stays readable by being denser.
            let blurred = crate::place::mode() == crate::place::Mode::LayerShell;
            let alpha = match (blurred, self.prefs.clear) {
                (true, false) => 0.58,
                (true, true) => 0.32,
                (false, false) => 0.9,
                (false, true) => 0.78,
            };
            with_alpha(base, alpha)
        } else {
            surface()
        };
        let root_opacity = if self.docked() && self.banner == Banner::None {
            ((h - BAR) / 90.0).clamp(0.0, 1.0)
        } else {
            1.0
        };

        let body_left = (w - WIDE) / 2.0;
        let body_opacity = if self.banner == Banner::None { open * open } else { 0.0 };
        let show_body = self.expanded || (self.moving && open > 0.01);
        let measured = self.measured.clone();
        let entity = cx.entity().downgrade();

        let mut root = div()
            .id("island")
            .track_focus(&self.focus)
            .size_full()
            .relative()
            .overflow_hidden()
            .rounded(px(corner))
            .bg(fill)
            .opacity(if idle_docked { 0.0 } else { root_opacity })
            .font_family("Inter")
            .text_color(ink())
            .on_hover(cx.listener(|this, hovered: &bool, _, cx| {
                if *hovered {
                    if !this.expanded && this.hover_since.is_none() {
                        this.hover_since = Some(now());
                    }
                } else {
                    this.hover_since = None;
                }
                cx.notify();
            }))
            .on_click(cx.listener(|this, _: &ClickEvent, _, cx| {
                if !this.expanded {
                    this.hover_since = None;
                    this.open_for(4.0, cx);
                }
            }))
            .on_key_down(cx.listener(|this, e: &KeyDownEvent, _, cx| {
                if e.keystroke.key == "escape" {
                    this.expand(false, cx);
                } else {
                    this.hold_until = now() + Duration::from_secs(6);
                }
            }));
        if self.prefs.glass {
            root = root.border_1().border_color(with_alpha(ink(), 0.10));
        }

        // The pill row.
        root = root.child(self.pill_row(cx).opacity(if self.banner == Banner::None { 1.0 } else { 0.0 }));

        if show_body {
            let body = div()
                .absolute()
                .top(px(BAR))
                .left(px(body_left))
                .w(px(WIDE))
                .opacity(body_opacity)
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .on_children_prepainted(move |bounds: Vec<gpui::Bounds<Pixels>>, _, cx: &mut App| {
                            let Some(b) = bounds.first() else { return };
                            let height = f32::from(b.size.height);
                            if (measured.get() - height).abs() > 0.5 {
                                measured.set(height);
                                let _ = entity.update(cx, |_, cx| cx.notify());
                            }
                        })
                        .child(match self.page {
                            Page::Main => self.main_page(cx).into_any_element(),
                            Page::Settings => self.settings_page(cx).into_any_element(),
                            Page::Azalea => self.azalea_page(cx).into_any_element(),
                        }),
                );
            root = root.child(body);
        }

        match self.banner {
            Banner::Song => root = root.child(self.song_banner()),
            Banner::Volume => root = root.child(self.volume_banner()),
            Banner::None => {}
        }
        root
    }
}

impl Island {
    fn pill_row(&self, cx: &mut Context<Self>) -> Div {
        let playing = self.track.as_ref().is_some_and(|t| t.playing);
        let timer = self.timer_left().is_some();
        let mut row = div().h(px(BAR - 2.0)).flex().items_center().pl(px(8.0)).pr(px(14.0)).gap(px(10.0));
        row = row.child(self.cover_box(24.0, 12.0));
        let line = self.headline();
        row = row.child(
            div()
                .id(("glance", self.lyric_turn))
                .flex_1()
                .min_w_0()
                .truncate()
                .text_size(px(13.0))
                .text_color(if timer { self.accent } else { ink() })
                .child(line)
                .with_animation(
                    ("glance-fly", self.lyric_turn),
                    Animation::new(Duration::from_millis(300)).with_easing(gpui::ease_out_quint()),
                    |el, t| el.opacity(t),
                ),
        );
        if !(playing && !self.expanded) {
            row = row.child(text(clock(), 13.0, dim()).flex_none());
        }
        if playing {
            let mut bars = div().h(px(14.0)).flex().items_center().gap(px(2.0)).flex_none();
            for h in self.bars {
                bars = bars.child(div().w(px(3.0)).h(px(h)).rounded(px(1.5)).bg(self.accent));
            }
            row = row.child(bars);
        }
        let _ = cx;
        row
    }

    fn cover_box(&self, side: f32, radius: f32) -> Div {
        let mut b = div().size(px(side)).rounded(px(radius)).bg(raised()).overflow_hidden().flex_none().flex().items_center().justify_center();
        match &self.cover {
            Some(image) => {
                b = b.child(img(image.clone()).size(px(side)).rounded(px(radius)).object_fit(ObjectFit::Cover));
            }
            None if side > 40.0 => {
                b = b.child(icon("music", side * 0.36).text_color(dim()));
            }
            None => {}
        }
        b
    }

    fn song_banner(&self) -> Div {
        let (title, artist) = self
            .track
            .as_ref()
            .map(|t| (t.title.clone(), t.artist.clone()))
            .unwrap_or_default();
        div()
            .absolute()
            .top_0()
            .left_0()
            .size_full()
            .flex()
            .items_center()
            .child(
                div()
                    .id(("song-banner", self.song_turn))
                    .flex()
                    .items_center()
                    .w_full()
                    .child(div().ml(px(12.0)).mr(px(14.0)).child(self.cover_box(54.0, 14.0)))
                    .child(
                        div()
                            .flex_1()
                            .min_w_0()
                            .mr(px(18.0))
                            .flex()
                            .flex_col()
                            .child(text(title, 15.0, ink()).font_weight(FontWeight::SEMIBOLD).truncate())
                            .child(text(artist, 12.0, dim()).truncate()),
                    )
                    .with_animation(
                        ("song-banner-in", self.song_turn),
                        Animation::new(Duration::from_millis(350)),
                        |el, t| el.opacity(t),
                    ),
            )
    }

    fn volume_banner(&self) -> Div {
        let v = self.volume.unwrap_or(Volume { level: 0.0, muted: false });
        let kind = if v.muted { "mute" } else if v.level < 0.5 { "quiet" } else { "loud" };
        let value = if v.muted { "Muted".to_string() } else { format!("{}%", (v.level * 100.0).round()) };
        let fill = if v.muted { 0.0 } else { LANE * v.level.min(1.0) };
        div()
            .absolute()
            .top_0()
            .left_0()
            .h(px(BAR))
            .w_full()
            .flex()
            .items_center()
            .child(div().ml(px(16.0)).mr(px(12.0)).child(icon(kind, 18.0)))
            .child(
                div()
                    .w(px(LANE))
                    .h(px(6.0))
                    .rounded(px(3.0))
                    .bg(raised())
                    .flex_none()
                    .child(div().h_full().w(px(fill)).rounded(px(3.0)).bg(self.accent)),
            )
            .child(text(value, 12.5, ink()).w(px(44.0)).ml(px(10.0)).mr(px(16.0)).flex().justify_end())
    }

    fn main_page(&self, cx: &mut Context<Self>) -> Div {
        let mut page = div().flex().flex_col().px(px(16.0)).pt(px(8.0)).pb(px(12.0));
        page = page.child(self.hero(cx));
        if self.prefs.lyrics && self.track.is_some() {
            page = page.child(self.lyric_box(cx));
        }
        if self.tarn.is_some() {
            page = page.child(self.tarn_row(cx));
        }
        page = page.child(
            div()
                .mt(px(14.0))
                .flex()
                .gap(px(8.0))
                .child(self.timer_card(cx))
                .child(self.clip_card(cx)),
        );
        page.child(self.foot(cx))
    }

    fn hero(&self, cx: &mut Context<Self>) -> Div {
        let track = self.track.clone();
        let (title, artist) = match &track {
            Some(t) => (t.title.clone(), if t.artist.is_empty() { "Unknown artist".into() } else { t.artist.clone() }),
            None => ("Nothing is playing".into(), "Start music or a video in any app.".into()),
        };
        let playing = track.as_ref().is_some_and(|t| t.playing);
        let length = track.as_ref().map(|t| t.length).unwrap_or(0.0);
        let elapsed = track
            .as_ref()
            .map(|t| (t.position + if t.playing { (now() - self.track_stamp).as_secs_f64() } else { 0.0 }).min(t.length.max(0.0)))
            .unwrap_or(0.0);
        let can_seek = track.as_ref().is_some_and(|t| t.can_seek);
        let progress = if length > 0.0 { (elapsed / length).clamp(0.0, 1.0) as f32 } else { 0.0 };
        let track_width = WIDE - 32.0 - 120.0 - 16.0;

        let seek = div()
            .id("seek")
            .mt(px(6.0))
            .py(px(5.0))
            .when(can_seek, |d| d.cursor_pointer())
            .child(
                div()
                    .h(px(6.0))
                    .w_full()
                    .rounded(px(3.0))
                    .bg(raised())
                    .child(div().h_full().w(px(track_width * progress)).rounded(px(3.0)).bg(self.accent)),
            )
            .on_mouse_down(
                MouseButton::Left,
                cx.listener(move |this, e: &gpui::MouseDownEvent, window, _| {
                    let Some(t) = this.track.clone() else { return };
                    if !t.can_seek {
                        return;
                    }
                    let _ = window;
                    // The bar starts after the cover and the page margin.
                    let left = (f32::from(window.viewport_size().width) - WIDE) / 2.0 + 16.0 + 120.0 + 16.0;
                    let x = (f32::from(e.position.x) - left).clamp(0.0, track_width);
                    let _ = this.channels.media.send(media::Command::SeekTo(x as f64 / track_width as f64 * t.length));
                }),
            );

        let play = div()
            .id("play")
            .size(px(46.0))
            .rounded_full()
            .bg(self.accent)
            .text_color(surface())
            .flex()
            .items_center()
            .justify_center()
            .cursor_pointer()
            .hover(|s| s.opacity(0.88))
            .active(|s| s.opacity(0.65))
            .child(icon(if playing { "pause" } else { "play" }, 22.0).text_color(surface()))
            .on_click(cx.listener(|this, _: &ClickEvent, _, _| {
                let _ = this.channels.media.send(media::Command::PlayPause);
            }));

        div()
            .flex()
            .items_center()
            .child(div().mr(px(16.0)).child(self.cover_box(120.0, 18.0)))
            .child(
                div()
                    .flex_1()
                    .min_w_0()
                    .flex()
                    .flex_col()
                    .child(text(title, 17.0, ink()).font_weight(FontWeight::SEMIBOLD).truncate())
                    .child(text(artist, 12.5, dim()).truncate())
                    .child(seek)
                    .child(
                        div()
                            .flex()
                            .justify_between()
                            .child(text(if length > 0.0 { stamp(elapsed) } else { String::new() }, 11.0, dim()))
                            .child(text(
                                if length > 0.0 { stamp(length) } else if track.is_some() { "Live".into() } else { String::new() },
                                11.0,
                                dim(),
                            )),
                    )
                    .child(
                        div()
                            .flex()
                            .justify_center()
                            .items_center()
                            .gap(px(6.0))
                            .child(round_button("prev", "previous", 38.0, 24.0, cx, |this, _, _| {
                                let _ = this.channels.media.send(media::Command::Previous);
                            }))
                            .child(play)
                            .child(round_button("next", "next", 38.0, 24.0, cx, |this, _, _| {
                                let _ = this.channels.media.send(media::Command::Next);
                            })),
                    ),
            )
    }

    fn lyric_box(&self, cx: &mut Context<Self>) -> impl IntoElement {
        let (now_line, next, bright) = match self.lyric_status() {
            Some(status) => (status.to_string(), String::new(), false),
            None => (self.lyric_now.clone(), self.lyric_next.clone(), true),
        };
        // Which result is shown: the source, or the song's own name once another one was picked.
        let source = match self.candidates.get(self.pick) {
            Some(c) if self.pick > 0 && c.source != "Tarn" => c.label.clone(),
            Some(c) => c.source.to_string(),
            None => String::new(),
        };
        let can_pick = self.candidates.len() > 1;
        let ready = self.lyric_state == LyricState::Ready;
        let offset = self.offset;

        let words = div()
            .id(("lyric", self.lyric_turn))
            .flex_1()
            .min_w_0()
            .flex()
            .flex_col()
            .items_center()
            .relative()
            .child(text(now_line, 15.0, if bright { ink() } else { dim() }).font_weight(FontWeight::SEMIBOLD).truncate().max_w_full())
            .child(text(next, 12.0, dim()).truncate().max_w_full())
            .with_animation(
                ("lyric-fly", self.lyric_turn),
                Animation::new(Duration::from_millis(360)).with_easing(gpui::ease_out_quint()),
                |el, t| el.opacity(t.min(1.0)).top(px(16.0 * (1.0 - t))),
            );

        let mut tools = div()
            .absolute()
            .right_0()
            .top_0()
            .h_full()
            .flex()
            .items_center()
            .gap(px(2.0))
            .opacity(0.0)
            .group_hover("lyrics", |s| s.opacity(1.0));
        if ready {
            tools = tools
                .child(small_button("later", "minus", "Lyrics 0.5 s later", cx, |this, cx| this.nudge_lyrics(0.5, cx)))
                .child(text(if offset == 0.0 { "0.0".to_string() } else { format!("{:+.1}", -offset) }, 10.5, dim()).w(px(26.0)).flex().justify_center())
                .child(small_button("sooner", "plus", "Lyrics 0.5 s sooner", cx, |this, cx| this.nudge_lyrics(-0.5, cx)));
            if can_pick {
                tools = tools.child(small_button("wrong", "flag", "Wrong lyrics: try the next result", cx, |this, cx| this.next_lyrics(cx)));
            }
        }

        div()
            .group("lyrics")
            .relative()
            .mt(px(12.0))
            .h(px(50.0))
            .overflow_hidden()
            .flex()
            .items_center()
            .child(words)
            .child(tools)
            .when(ready && !source.is_empty(), |d| {
                d.child(text(source, 9.5, with_alpha(dim(), 0.55)).absolute().left_0().bottom_0().max_w(px(160.0)).truncate())
            })
    }

    fn tarn_row(&self, cx: &mut Context<Self>) -> Div {
        let (note, liked, shuffle, repeat) = match &self.tarn_state {
            None => ("Asking Tarn".to_string(), false, false, String::new()),
            Some(None) => ("Tarn is not answering. Copy its remote link again in Settings.".to_string(), false, false, String::new()),
            Some(Some(state)) => {
                let queue = state.get("queue").and_then(Value::as_array);
                let after = queue.and_then(|q| q.get(1));
                let note = match after {
                    Some(next) => format!("Up next: {}", crate::web::text(next, "title")),
                    None => "Tarn: nothing queued after this".into(),
                };
                (note, crate::web::flag(state, "liked"), crate::web::flag(state, "shuffle"), crate::web::text(state, "repeat"))
            }
        };
        let lit = |on: bool| if on { self.accent } else { ink() };
        div()
            .mt(px(10.0))
            .ml(px(4.0))
            .flex()
            .items_center()
            .child(text(note, 12.0, dim()).flex_1().min_w_0().truncate())
            .child(tinted_button("heart", if liked { "heart-full" } else { "heart" }, 34.0, 18.0, lit(liked), cx, |this, _, _| this.tell_tarn("like")))
            .child(tinted_button("shuffle", "shuffle", 34.0, 18.0, lit(shuffle), cx, |this, _, _| this.tell_tarn("shuffle")))
            .child(tinted_button(
                "repeat",
                if repeat == "one" { "repeat-one" } else { "repeat" },
                34.0,
                18.0,
                lit(repeat == "all" || repeat == "one"),
                cx,
                |this, _, _| this.tell_tarn("repeat"),
            ))
    }

    fn timer_card(&self, cx: &mut Context<Self>) -> Div {
        let (big, note, color) = match self.timer_left() {
            Some(left) => (left, "remaining", self.accent),
            None if self.timer_done => ("00:00".to_string(), "Time is up", self.accent),
            None => ("00:00".to_string(), "Pick a length", dim()),
        };
        let mut presets = div().mt(px(10.0)).flex().justify_center().items_center().gap(px(4.0));
        for minutes in [5u64, 15, 25] {
            presets = presets.child(
                chip(("timer", minutes as usize), format!("{minutes}m"), cx, move |this, cx| {
                    this.timer_end = Some(now() + Duration::from_secs(minutes * 60));
                    this.timer_done = false;
                    this.publish();
                    cx.notify();
                })
                .w(px(40.0)),
            );
        }
        presets = presets.child(round_button("stop", "stop", 32.0, 16.0, cx, |this, _, cx| {
            this.timer_end = None;
            this.timer_done = false;
            this.publish();
            cx.notify();
        }));
        card()
            .w(px(200.0))
            .flex_none()
            .child(text(big, 34.0, color).font_weight(FontWeight::LIGHT).flex().justify_center())
            .child(text(note, 12.0, dim()).flex().justify_center())
            .child(presets)
    }

    fn clip_card(&self, cx: &mut Context<Self>) -> Div {
        let mut c = card().flex_1().min_w_0();
        if let Some(note) = &self.clip_note {
            return c.child(text(note.clone(), 12.0, dim()).m(px(6.0)));
        }
        if self.history.is_empty() {
            let note = if self.prefs.clipboard {
                "Copy some text and it shows up here."
            } else {
                "Clipboard history is off. Turn it on in Settings."
            };
            return c.child(text(note, 12.0, dim()).m(px(6.0)));
        }
        for (i, item) in self.history.iter().take(3).enumerate() {
            let copy = item.clone();
            let shown: String = item.trim().replace(['\r', '\n'], " ").chars().take(200).collect();
            c = c.child(
                div()
                    .id(("clip", i))
                    .my(px(2.0))
                    .h(px(30.0))
                    .px(px(8.0))
                    .rounded(px(9.0))
                    .bg(raised())
                    .border_2()
                    .border_color(gpui::transparent_black())
                    .hover(|s| s.border_color(hover()))
                    .active(|s| s.opacity(0.65))
                    .cursor_pointer()
                    .flex()
                    .items_center()
                    .gap(px(8.0))
                    .child(icon("copy", 14.0).text_color(dim()))
                    .child(text(shown, 12.0, ink()).flex_1().min_w_0().truncate())
                    .on_click(cx.listener(move |this, _: &ClickEvent, _, _| {
                        let _ = this.channels.copy.send(copy.clone());
                    })),
            );
        }
        c
    }

    fn foot(&self, cx: &mut Context<Self>) -> Div {
        let mut right = div().flex().items_center();
        if let Some((level, charging)) = self.battery {
            right = right.child(
                div()
                    .flex()
                    .items_center()
                    .mr(px(10.0))
                    .child(text(format!("{level}%"), 12.0, dim()).mr(px(7.0)))
                    .child(
                        div()
                            .w(px(25.0))
                            .h(px(13.0))
                            .rounded(px(4.0))
                            .border_1()
                            .border_color(dim())
                            .p(px(1.5))
                            .child(div().h_full().w(px(20.0 * level as f32 / 100.0)).rounded(px(1.5)).bg(if charging { self.accent } else { ink() })),
                    )
                    .child(div().w(px(2.0)).h(px(5.0)).ml(px(1.0)).rounded(px(1.0)).bg(dim())),
            );
        }
        if find_program("tarn").is_some() || find_program("tarn-gpui").is_some() {
            right = right.child(round_button("open-tarn", "music", 32.0, 18.0, cx, |_, _, _| {
                launch(&["tarn", "tarn-gpui"]);
            }));
        }
        if self.azalea.is_some() || find_program("azalea").is_some() {
            right = right.child(round_button("servers", "server", 32.0, 18.0, cx, |this, _, cx| this.go_to(Page::Azalea, cx)));
        }
        right = right
            .child(round_button("gear", "gear", 32.0, 19.0, cx, |this, _, cx| this.go_to(Page::Settings, cx)))
            .child(round_button("quit", "power", 32.0, 17.0, cx, |_, _, cx| cx.quit()));

        div()
            .mt(px(10.0))
            .flex()
            .items_center()
            .justify_between()
            .child(
                div()
                    .flex()
                    .items_center()
                    .child(round_button("vol-down", "quiet", 32.0, 19.0, cx, |this, _, _| {
                        let _ = this.channels.audio.control.send(Control::Change(-0.05));
                    }))
                    .child(round_button("vol-mute", "mute", 32.0, 19.0, cx, |this, _, _| {
                        let _ = this.channels.audio.control.send(Control::ToggleMute);
                    }))
                    .child(round_button("vol-up", "loud", 32.0, 19.0, cx, |this, _, _| {
                        let _ = this.channels.audio.control.send(Control::Change(0.05));
                    })),
            )
            .child(right)
    }

    fn header(&self, title: &str, cx: &mut Context<Self>) -> Div {
        div()
            .flex()
            .items_center()
            .mb(px(8.0))
            .child(round_button("back", "back", 32.0, 16.0, cx, |this, _, cx| this.go_to(Page::Main, cx)))
            .child(text(title.to_string(), 17.0, ink()).font_weight(FontWeight::SEMIBOLD).ml(px(8.0)))
    }

    fn settings_page(&self, cx: &mut Context<Self>) -> Div {
        let p = &self.prefs;
        let mut page = div()
            .id(("settings", self.page_turn))
            .flex()
            .flex_col()
            .px(px(16.0))
            .pt(px(4.0))
            .pb(px(14.0))
            .child(self.header("Settings", cx))
            .child(self.picker("look", "Liquid glass", "Classic black", p.glass, cx, |p, v| p.glass = v))
            .child(self.picker("place", "Top of screen", "In the panel", !p.in_taskbar, cx, |p, v| p.in_taskbar = !v));

        type Flip = fn(&mut Prefs);
        let rows: [(&str, &str, &str, bool, Flip); 9] = [
            ("clear", "Clear glass", "Less frost", p.clear, |p| p.clear = !p.clear),
            ("cover", "Colour from album art", "Tint from the cover", p.cover_color, |p| p.cover_color = !p.cover_color),
            ("songpop", "New song pop-up", "When the track changes", p.song_popup, |p| p.song_popup = !p.song_popup),
            ("volpop", "Volume pop-up", "When the level changes", p.volume_popup, |p| p.volume_popup = !p.volume_popup),
            ("clips", "Clipboard history", "Off also forgets it", p.clipboard, |p| p.clipboard = !p.clipboard),
            ("lyrics", "Lyrics", "Sends song to lrclib.net", p.lyrics, |p| p.lyrics = !p.lyrics),
            ("pill", "Lyrics in the pill", "While closed", p.lyrics_in_pill, |p| p.lyrics_in_pill = !p.lyrics_in_pill),
            ("spectrum", "Equalizer from the sound", "Desktop may show its recording icon", p.spectrum, |p| p.spectrum = !p.spectrum),
            ("login", "Start at login", "Adds an autostart entry", prefs::starts_at_login(), |_| {}),
        ];
        let mut grid = div().mt(px(6.0)).flex().flex_wrap();
        for (id, label, hint, on, flip) in rows {
            let is_login = id == "login";
            grid = grid.child(self.toggle(id, label, hint, on, cx, move |this, cx| {
                if is_login {
                    let want = !prefs::starts_at_login();
                    if let Err(e) = prefs::set_start_at_login(want) {
                        this.note = e;
                    }
                    cx.notify();
                } else {
                    flip(&mut this.prefs);
                    this.apply_prefs(cx);
                }
            }));
        }
        page = page.child(grid);
        page = page.child(self.connection("Tarn", "Like, shuffle, repeat and up next", true, cx));
        page = page.child(self.connection("Azalea", "Your servers, one click to connect", false, cx));
        if !self.note.is_empty() {
            page = page.child(text(self.note.clone(), 11.5, dim()).mx(px(8.0)).mt(px(4.0)));
        }
        div().child(page.with_animation(
            ("settings-in", self.page_turn),
            Animation::new(Duration::from_millis(320)).with_easing(gpui::ease_out_quint()),
            |el, t| el.opacity(t).left(px(40.0 * (1.0 - t))),
        ))
    }

    fn picker(
        &self,
        id: &'static str,
        first: &'static str,
        second: &'static str,
        is_first: bool,
        cx: &mut Context<Self>,
        set: fn(&mut Prefs, bool),
    ) -> Div {
        let moves = id == "place";
        let side = |label: &'static str, on: bool, value: bool, cx: &mut Context<Self>| {
            div()
                .id((id, value as usize))
                .flex_1()
                .h(px(30.0))
                .rounded(px(9.0))
                .bg(if on { self.accent } else { raised() })
                .text_color(if on { surface() } else { ink() })
                .text_size(px(12.0))
                .flex()
                .items_center()
                .justify_center()
                .cursor_pointer()
                .border_2()
                .border_color(gpui::transparent_black())
                .hover(|s| s.border_color(hover()))
                .active(|s| s.opacity(0.65))
                .child(label)
                .on_click(cx.listener(move |this, _: &ClickEvent, _, cx| {
                    let before = this.prefs.clone();
                    set(&mut this.prefs, value);
                    if moves && before.in_taskbar != this.prefs.in_taskbar {
                        this.reopen = true;
                    }
                    this.apply_prefs(cx);
                }))
        };
        div()
            .mb(px(6.0))
            .flex()
            .gap(px(6.0))
            .child(side(first, is_first, true, cx))
            .child(side(second, !is_first, false, cx))
    }

    fn toggle(
        &self,
        id: &'static str,
        label: &'static str,
        hint: &'static str,
        on: bool,
        cx: &mut Context<Self>,
        flip: impl Fn(&mut Island, &mut Context<Island>) + 'static,
    ) -> Stateful<Div> {
        let knob = div()
            .absolute()
            .top(px(3.0))
            .size(px(18.0))
            .rounded_full()
            .bg(gpui::white())
            .with_animation(
                (id, on as usize),
                Animation::new(Duration::from_millis(260)).with_easing(gpui::ease_out_quint()),
                move |el, t| el.left(px(3.0 + if on { 16.0 * t } else { 16.0 * (1.0 - t) })),
            );
        div()
            .id(id)
            .w(px((WIDE - 32.0) / 2.0))
            .h(px(42.0))
            .px(px(8.0))
            .rounded(px(9.0))
            .border_2()
            .border_color(gpui::transparent_black())
            .hover(|s| s.border_color(hover()))
            .cursor_pointer()
            .flex()
            .items_center()
            .gap(px(8.0))
            .child(
                div()
                    .flex_1()
                    .min_w_0()
                    .flex()
                    .flex_col()
                    .child(text(label, 12.5, ink()).truncate())
                    .child(text(hint, 10.5, dim()).truncate()),
            )
            .child(div().relative().w(px(40.0)).h(px(24.0)).rounded(px(12.0)).bg(if on { self.accent } else { raised() }).flex_none().child(knob))
            .on_click(cx.listener(move |this, _: &ClickEvent, _, cx| flip(this, cx)))
    }

    fn connection(&self, name: &'static str, hint: &'static str, is_tarn: bool, cx: &mut Context<Self>) -> Div {
        let linked = if is_tarn { self.tarn.is_some() } else { self.azalea.is_some() };
        div()
            .mt(px(8.0))
            .ml(px(8.0))
            .flex()
            .items_center()
            .child(
                div()
                    .flex_1()
                    .flex()
                    .flex_col()
                    .child(text(name, 13.0, ink()))
                    .child(text(if linked { "Connected" } else { hint }, 11.0, dim())),
            )
            .child(
                chip(name, if linked { "Disconnect" } else { "Connect" }, cx, move |this, cx| {
                    this.note.clear();
                    if if is_tarn { this.tarn.is_some() } else { this.azalea.is_some() } {
                        this.disconnect(is_tarn);
                    } else {
                        this.note = this.connect(is_tarn);
                    }
                    cx.notify();
                })
                .w(px(96.0)),
            )
    }

    fn azalea_page(&self, cx: &mut Context<Self>) -> Div {
        let open = chip("open-azalea", "Open Azalea", cx, |this, cx| {
            if !services::tell_azalea("show") && !launch(&["azalea"]) {
                this.azalea_note = "Azalea was not found.".into();
            }
            cx.notify();
        })
        .px(px(14.0));
        let mut page = div()
            .id(("azalea", self.page_turn))
            .flex()
            .flex_col()
            .px(px(16.0))
            .pt(px(4.0))
            .pb(px(14.0))
            .child(div().flex().items_center().justify_between().child(self.header("Azalea servers", cx)).child(open))
            .child(text(self.azalea_note.clone(), 12.0, dim()).mx(px(8.0)).my(px(4.0)));
        if let Hosts::List(list) = &self.hosts {
            let mut grid = div().flex().flex_wrap();
            for (i, host) in list.iter().take(10).enumerate() {
                let (a, b) = (host.clone(), host.clone());
                grid = grid.child(
                    div()
                        .id(("host", i))
                        .w(px((WIDE - 32.0) / 2.0 - 6.0))
                        .m(px(3.0))
                        .h(px(44.0))
                        .px(px(8.0))
                        .rounded(px(9.0))
                        .bg(raised())
                        .border_2()
                        .border_color(gpui::transparent_black())
                        .hover(|s| s.border_color(hover()))
                        .active(|s| s.opacity(0.65))
                        .cursor_pointer()
                        .flex()
                        .flex_col()
                        .justify_center()
                        .child(text(host.name.clone(), 13.0, ink()).truncate())
                        .child(text(format!("{}@{}", host.user, host.address), 11.0, dim()).truncate())
                        .on_click(cx.listener(move |this, _: &ClickEvent, _, cx| {
                            this.connect_host(&a);
                            cx.notify();
                        }))
                        .on_mouse_up(
                            MouseButton::Right,
                            cx.listener(move |this, _, _, cx| {
                                this.copy_ssh(&b);
                                cx.notify();
                            }),
                        ),
                );
            }
            page = page.child(grid);
        }
        div().child(page.with_animation(
            ("azalea-in", self.page_turn),
            Animation::new(Duration::from_millis(320)).with_easing(gpui::ease_out_quint()),
            |el, t| el.opacity(t).left(px(40.0 * (1.0 - t))),
        ))
    }
}

fn card() -> Div {
    div().bg(card_bg()).rounded(px(20.0)).pt(px(8.0)).px(px(8.0)).pb(px(10.0)).flex().flex_col()
}

fn card_bg() -> Rgba {
    crate::theme::card()
}

fn round_button(
    id: &'static str,
    glyph_name: &'static str,
    side: f32,
    glyph: f32,
    cx: &mut Context<Island>,
    click: impl Fn(&mut Island, &mut Window, &mut Context<Island>) + 'static,
) -> Stateful<Div> {
    tinted_button(id, glyph_name, side, glyph, ink(), cx, click)
}

fn tinted_button(
    id: &'static str,
    glyph_name: &'static str,
    side: f32,
    glyph: f32,
    color: Rgba,
    cx: &mut Context<Island>,
    click: impl Fn(&mut Island, &mut Window, &mut Context<Island>) + 'static,
) -> Stateful<Div> {
    div()
        .id(id)
        .size(px(side))
        .mx(px(3.0))
        .rounded_full()
        .flex()
        .items_center()
        .justify_center()
        .flex_none()
        .cursor_pointer()
        .border_2()
        .border_color(gpui::transparent_black())
        .hover(|s| s.border_color(hover()))
        .active(|s| s.opacity(0.65))
        .child(icon(glyph_name, glyph).text_color(color))
        .on_click(cx.listener(move |this, _: &ClickEvent, window, cx| {
            click(this, window, cx);
            cx.notify();
        }))
}

fn small_button(
    id: &'static str,
    glyph_name: &'static str,
    _label: &'static str,
    cx: &mut Context<Island>,
    click: impl Fn(&mut Island, &mut Context<Island>) + 'static,
) -> Stateful<Div> {
    div()
        .id(id)
        .size(px(24.0))
        .rounded_full()
        .flex()
        .items_center()
        .justify_center()
        .text_color(dim())
        .cursor_pointer()
        .hover(|s| s.bg(raised()).text_color(ink()))
        .active(|s| s.opacity(0.65))
        .child(icon(glyph_name, 13.0).text_color(dim()))
        .on_click(cx.listener(move |this, _: &ClickEvent, _, cx| click(this, cx)))
}

fn chip(
    id: impl Into<gpui::ElementId>,
    label: impl Into<SharedString>,
    cx: &mut Context<Island>,
    click: impl Fn(&mut Island, &mut Context<Island>) + 'static,
) -> Stateful<Div> {
    div()
        .id(id)
        .h(px(30.0))
        .rounded(px(9.0))
        .bg(raised())
        .text_size(px(12.0))
        .flex()
        .items_center()
        .justify_center()
        .cursor_pointer()
        .border_2()
        .border_color(gpui::transparent_black())
        .hover(|s| s.border_color(hover()))
        .active(|s| s.opacity(0.65))
        .child(label.into())
        .on_click(cx.listener(move |this, _: &ClickEvent, _, cx| click(this, cx)))
}

pub fn audio_volume_changed(send: &futures::channel::mpsc::UnboundedSender<Msg>, v: audio::Volume) {
    let _ = send.unbounded_send(Msg::Volume(v));
}

pub fn bus_request(send: &futures::channel::mpsc::UnboundedSender<Msg>, r: bus::Request) {
    let _ = send.unbounded_send(Msg::Bus(r));
}
