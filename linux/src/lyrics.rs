//! Synced lyrics: Tarn's own when the song plays in Tarn, otherwise lrclib.net.
//!
//! lrclib is asked in several ways (exact match, then searches with a cleaned title, the
//! "Artist - Title" form video uploads use, and free text). Every synced result is scored on
//! title, artist and length, so "wrong lyrics" can step to the next best one.

use std::collections::HashMap;
use std::sync::Mutex;

use regex::Regex;
use serde_json::Value;
use url::form_urlencoded::byte_serialize;

use crate::web;

#[derive(Clone, Debug)]
pub struct Line {
    pub at: f64,
    pub text: String,
}

#[derive(Clone, Debug)]
pub struct Candidate {
    pub id: String,
    pub source: &'static str,
    pub label: String,
    pub lines: Vec<Line>,
    score: f64,
}

/// None when lrclib.net could not be reached, an empty list when it has no timed lyrics.
pub type Found = Option<Vec<Candidate>>;

static CACHE: Mutex<Option<HashMap<String, Vec<Candidate>>>> = Mutex::new(None);

pub fn find(artist: &str, title: &str, album: &str, seconds: f64) -> Found {
    let key = format!("{artist}|{title}");
    if let Some(known) = CACHE.lock().unwrap().get_or_insert_with(HashMap::new).get(&key) {
        return Some(known.clone());
    }

    let name = clean(title);
    let singer = first_artist(artist);
    let mut all: Vec<Candidate> = Vec::new();
    let mut reached = false;

    let take = |found: Option<Vec<Value>>, all: &mut Vec<Candidate>, reached: &mut bool, a: &str, t: &str| {
        let Some(items) = found else { return };
        *reached = true;
        for item in items {
            if let Some(c) = candidate(&item, a, t, seconds) {
                if !all.iter().any(|o| o.id == c.id) {
                    all.push(c);
                }
            }
        }
    };

    // 1. lrclib's own exact lookup, which also matches the length within a couple of seconds.
    if seconds > 0.0 {
        let mut url = format!(
            "https://lrclib.net/api/get?artist_name={}&track_name={}&duration={}",
            enc(&singer),
            enc(&name),
            seconds.round()
        );
        if !album.is_empty() {
            url.push_str(&format!("&album_name={}", enc(album)));
        }
        match web::get(&url, None) {
            Some(item) => take(Some(vec![item]), &mut all, &mut reached, &singer, &name),
            // A 404 is an answer too; only count the network as down if search fails as well.
            None => {}
        }
    }
    let good = |all: &Vec<Candidate>| all.iter().any(|c| c.score > 2.4);

    // 2. Search on the cleaned title and the first artist. Always, so "wrong lyrics" has others to offer.
    let url = format!("https://lrclib.net/api/search?track_name={}&artist_name={}", enc(&name), enc(&singer));
    take(search(&url), &mut all, &mut reached, &singer, &name);
    // 3. Video uploads often put "Artist - Title" in the title and the channel in the artist.
    if !good(&all) {
        if let Some((a, t)) = name.split_once(" - ") {
            let (a, t) = (a.trim().to_string(), clean(t));
            let url = format!("https://lrclib.net/api/search?track_name={}&artist_name={}", enc(&t), enc(&a));
            take(search(&url), &mut all, &mut reached, &a, &t);
        }
    }
    // 4. Free text, for titles in another script or with unusual punctuation.
    if !good(&all) {
        let url = format!("https://lrclib.net/api/search?q={}", enc(&format!("{singer} {name}")));
        take(search(&url), &mut all, &mut reached, &singer, &name);
    }

    if !reached {
        return None;
    }
    all.retain(|c| c.score > 0.9);
    all.sort_by(|a, b| b.score.partial_cmp(&a.score).unwrap_or(std::cmp::Ordering::Equal));
    all.truncate(8);
    CACHE.lock().unwrap().get_or_insert_with(HashMap::new).insert(key, all.clone());
    Some(all)
}

/// Tarn's lyrics for its current song, from YouTube Music. Only synced ones are useful here.
pub fn from_tarn(answer: &Value) -> Option<Candidate> {
    if !answer.get("synced").and_then(Value::as_bool).unwrap_or(false) {
        return None;
    }
    let lines: Vec<Line> = answer
        .get("lines")?
        .as_array()?
        .iter()
        .filter_map(|l| {
            Some(Line { at: l.get("start_ms")?.as_f64()? / 1000.0, text: web::text(l, "text").trim().to_string() })
        })
        .collect();
    (!lines.is_empty()).then(|| Candidate {
        id: "tarn".into(),
        source: "Tarn",
        label: "Tarn".into(),
        lines,
        score: 10.0,
    })
}

fn search(url: &str) -> Option<Vec<Value>> {
    web::get(url, None)?.as_array().cloned()
}

fn enc(s: &str) -> String {
    byte_serialize(s.as_bytes()).collect()
}

fn candidate(item: &Value, artist: &str, title: &str, seconds: f64) -> Option<Candidate> {
    let synced = web::text(item, "syncedLyrics");
    if synced.trim().is_empty() {
        return None;
    }
    let length = item.get("duration").and_then(Value::as_f64).unwrap_or(0.0);
    let gap = if seconds > 0.0 && length > 0.0 { (length - seconds).abs() } else { 0.0 };
    if gap > 15.0 {
        return None;
    }
    let their_title = web::text(item, "trackName");
    let their_artist = web::text(item, "artistName");
    let score = 2.0 * likeness(&clean(&their_title), title) + likeness(&their_artist, artist) - gap / 8.0;
    let lines = parse_timed(&synced);
    if lines.is_empty() {
        return None;
    }
    Some(Candidate {
        id: web::text(item, "id"),
        source: "lrclib.net",
        label: format!("{their_artist} – {their_title}"),
        lines,
        score,
    })
}

/// Shared words over all words, after folding case and punctuation. 1 is the same, 0 is nothing alike.
fn likeness(a: &str, b: &str) -> f64 {
    let words = |s: &str| -> Vec<String> {
        s.to_lowercase()
            .split(|c: char| !c.is_alphanumeric())
            .filter(|w| !w.is_empty())
            .map(String::from)
            .collect()
    };
    let (a, b) = (words(a), words(b));
    if a.is_empty() || b.is_empty() {
        return 0.0;
    }
    let shared = a.iter().filter(|w| b.contains(w)).count() as f64;
    shared / (a.len().max(b.len()) as f64)
}

pub fn first_artist(artist: &str) -> String {
    let re = Regex::new(r"(?i),|&| x | feat\.? | ft\.? | - Topic$").unwrap();
    let first = re.split(artist).next().unwrap_or(artist).trim().to_string();
    first
}

pub fn clean(title: &str) -> String {
    let tags = Regex::new(
        r"(?i)[(\[][^)\]]*(official|video|audio|lyric|visuali[sz]er|remaster|clip|4k|hd|live|explicit|mv)[^)\]]*[)\]]",
    )
    .unwrap();
    let s = tags.replace_all(title, "");
    let s = s.split('|').next().unwrap_or("");
    let feat = Regex::new(r"(?i)\s[(\[]?(feat\.?|ft\.?|featuring)\s.*$").unwrap();
    let s = feat.replace(s, "");
    let space = Regex::new(r"\s+").unwrap();
    space.replace_all(&s, " ").trim().to_string()
}

pub fn parse_timed(text: &str) -> Vec<Line> {
    let tag = Regex::new(r"\[(\d+):(\d+(?:\.\d+)?)\]").unwrap();
    let mut lines = Vec::new();
    for row in text.lines() {
        let tags: Vec<_> = tag.captures_iter(row).collect();
        let Some(last) = tags.last() else { continue };
        let words = row[last.get(0).unwrap().end()..].trim().to_string();
        for t in &tags {
            let at = t[1].parse::<f64>().unwrap_or(0.0) * 60.0 + t[2].parse::<f64>().unwrap_or(0.0);
            lines.push(Line { at, text: words.clone() });
        }
    }
    lines.sort_by(|a, b| a.at.partial_cmp(&b.at).unwrap_or(std::cmp::Ordering::Equal));
    lines
}

/// What the user picked per song: a timing offset and which result to use. Kept between runs.
pub mod choices {
    use super::*;

    #[derive(Clone, Default, serde::Serialize, serde::Deserialize)]
    pub struct Choice {
        #[serde(default)]
        pub offset: f64,
        #[serde(default)]
        pub pick: Option<String>,
    }

    fn file() -> std::path::PathBuf {
        crate::prefs::dir().join("lyrics.json")
    }

    static ALL: Mutex<Option<HashMap<String, Choice>>> = Mutex::new(None);

    fn with<R>(f: impl FnOnce(&mut HashMap<String, Choice>) -> R) -> R {
        let mut guard = ALL.lock().unwrap();
        let map = guard.get_or_insert_with(|| {
            std::fs::read_to_string(file()).ok().and_then(|t| serde_json::from_str(&t).ok()).unwrap_or_default()
        });
        f(map)
    }

    pub fn get(key: &str) -> Choice {
        with(|m| m.get(key).cloned().unwrap_or_default())
    }

    pub fn set(key: &str, choice: Choice) {
        let text = with(|m| {
            if choice.offset == 0.0 && choice.pick.is_none() {
                m.remove(key);
            } else {
                m.insert(key.to_string(), choice);
            }
            serde_json::to_string(m).unwrap_or_default()
        });
        let _ = std::fs::create_dir_all(crate::prefs::dir());
        let _ = std::fs::write(file(), text);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn cleans_titles() {
        assert_eq!(clean("Song (Official Video)"), "Song");
        assert_eq!(clean("Song [Lyric Video] | Label"), "Song");
        assert_eq!(clean("Song feat. Someone"), "Song");
        assert_eq!(clean("Song (feat. Someone)"), "Song");
        assert_eq!(first_artist("A, B & C"), "A");
        assert_eq!(first_artist("Band - Topic"), "Band");
    }

    #[test]
    fn parses_repeated_tags() {
        let lines = parse_timed("[00:01.00][00:05.50]Hi\n[00:03.00]There\nno tag");
        let at: Vec<f64> = lines.iter().map(|l| l.at).collect();
        assert_eq!(at, vec![1.0, 3.0, 5.5]);
        assert_eq!(lines[2].text, "Hi");
    }

    #[test]
    fn likeness_folds_case() {
        assert_eq!(likeness("Hello, World", "hello world"), 1.0);
        assert!(likeness("Hello", "Goodbye") < 0.1);
    }
}

#[cfg(test)]
mod network {
    use super::*;

    /// cargo test -- --ignored network
    #[test]
    #[ignore]
    fn finds_common_songs() {
        let found = find("Daft Punk", "Get Lucky (Official Audio) ft. Pharrell Williams, Nile Rodgers", "", 248.0).expect("reachable");
        assert!(!found.is_empty());
        println!("{} results, best: {}", found.len(), found[0].label);
        let video = find("Some Channel", "Queen - Bohemian Rhapsody (Official Video Remastered)", "", 355.0).expect("reachable");
        assert!(!video.is_empty());
        println!("video form: {}", video[0].label);
    }
}
