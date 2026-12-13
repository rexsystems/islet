//! Islet's own icons, the same paths as Icons.cs on a 24 unit grid. GPUI draws an SVG as a mask in
//! the current text colour, so every icon is black here and takes its colour from where it sits.

use std::borrow::Cow;

use gpui::{AssetSource, Result, SharedString};

const SPEAKER: &str = "M4,9.5 L7,9.5 L12,5.5 L12,18.5 L7,14.5 L4,14.5 Z";
const NEAR: &str = "M15.5,9.2 C17,10.8 17,13.2 15.5,14.8";
const FAR: &str = "M18,6.5 C21.2,9.6 21.2,14.4 18,17.5";
const HEART: &str = "M12,19.5 C5,15 3.5,11.5 3.5,9 C3.5,6.2 5.6,4.5 8,4.5 C9.8,4.5 11.3,5.6 12,7 C12.7,5.6 14.2,4.5 16,4.5 C18.4,4.5 20.5,6.2 20.5,9 C20.5,11.5 19,15 12,19.5 Z";
const LOOP: &str = "M7,7 L16,7 C18.5,7 20,9 20,11.5 M17,17 L8,17 C5.5,17 4,15 4,12.5 M14.5,4.5 L17,7 L14.5,9.5 M9.5,14.5 L7,17 L9.5,19.5";

/// (path data, stroke width, filled)
fn parts(name: &str) -> Vec<(String, f32, bool)> {
    let s = |d: &str, w: f32| (d.to_string(), w, true);
    let l = |d: &str, w: f32| (d.to_string(), w, false);
    match name {
        "play" => vec![s("M8,5 L19,12 L8,19 Z", 3.0)],
        "pause" => vec![s("M7,5.5 L9,5.5 L9,18.5 L7,18.5 Z M15,5.5 L17,5.5 L17,18.5 L15,18.5 Z", 3.0)],
        "next" => vec![s("M3.5,7 L11,12 L3.5,17 Z M13,7 L20.5,12 L13,17 Z", 2.6)],
        "previous" => vec![s("M20.5,7 L13,12 L20.5,17 Z M11,7 L3.5,12 L11,17 Z", 2.6)],
        "quiet" => vec![s(SPEAKER, 2.0), l(NEAR, 2.0)],
        "loud" => vec![s(SPEAKER, 2.0), l(NEAR, 2.0), l(FAR, 2.0)],
        "mute" => vec![s(SPEAKER, 2.0), l("M15.5,9.5 L20.5,14.5 M20.5,9.5 L15.5,14.5", 2.0)],
        "stop" => vec![s("M7.5,7.5 L16.5,7.5 L16.5,16.5 L7.5,16.5 Z", 3.0)],
        "power" => vec![l("M12,3.5 L12,11", 2.4), l("M7.6,6.4 C2.6,10 4,20.5 12,20.5 C20,20.5 21.4,10 16.4,6.4", 2.4)],
        "gear" => vec![(gear(), 1.4, true)],
        "copy" => vec![l("M9,9 L20,9 L20,20 L9,20 Z", 2.2), l("M15,4 L4,4 L4,15", 2.2)],
        "music" => vec![
            l("M10,17 L10,6 L19,4 L19,15", 2.2),
            s("M10,17.5 A3,2.5 0 1 1 4,17.5 A3,2.5 0 1 1 10,17.5 Z M19,15.5 A3,2.5 0 1 1 13,15.5 A3,2.5 0 1 1 19,15.5 Z", 0.5),
        ],
        "heart" => vec![l(HEART, 2.2)],
        "heart-full" => vec![s(HEART, 2.2)],
        "shuffle" => vec![
            l("M4,7 L7,7 C11,7 13,17 17,17 L19,17 M4,17 L7,17 C11,17 13,7 17,7 L19,7", 2.2),
            l("M17,4.5 L20,7 L17,9.5 M17,14.5 L20,17 L17,19.5", 2.2),
        ],
        "repeat" => vec![l(LOOP, 2.2)],
        "repeat-one" => vec![l(LOOP, 2.2), l("M11,10.5 L12.5,9.5 L12.5,15", 2.0)],
        "server" => vec![
            l("M5,4.5 L19,4.5 L19,10 L5,10 Z M5,14 L19,14 L19,19.5 L5,19.5 Z", 2.2),
            l("M8,7.25 L8.1,7.25 M8,16.75 L8.1,16.75", 2.6),
        ],
        "back" => vec![l("M15,5 L8,12 L15,19", 2.8)],
        "flag" => vec![l("M6,20.5 L6,4 M6,4.5 L17.5,4.5 L14.5,8.75 L17.5,13 L6,13", 2.2)],
        "minus" => vec![l("M7,12 L17,12", 2.4)],
        "plus" => vec![l("M7,12 L17,12 M12,7 L12,17", 2.4)],
        _ => vec![],
    }
}

/// Eight teeth around a hub; the even-odd rule cuts the centre hole.
fn gear() -> String {
    let mut path = String::new();
    for tooth in 0..8 {
        let middle = tooth as f64 * std::f64::consts::PI / 4.0;
        let angles = [middle - 0.27, middle - 0.16, middle + 0.16, middle + 0.27];
        let radii = [7.4, 10.0, 10.0, 7.4];
        for i in 0..4 {
            let cmd = if tooth == 0 && i == 0 { "M" } else { "L" };
            path.push_str(&format!(
                "{cmd}{:.2},{:.2} ",
                12.0 + radii[i] * angles[i].cos(),
                12.0 + radii[i] * angles[i].sin()
            ));
        }
    }
    path + "Z M15.2,12 A3.2,3.2 0 1 1 8.8,12 A3.2,3.2 0 1 1 15.2,12 Z"
}

pub fn svg_of(name: &str) -> Option<String> {
    let parts = parts(name);
    if parts.is_empty() {
        return None;
    }
    let mut body = String::new();
    for (d, width, filled) in parts {
        let fill = if filled { "black" } else { "none" };
        body.push_str(&format!(
            r#"<path d="{d}" fill="{fill}" fill-rule="evenodd" stroke="black" stroke-width="{width}" stroke-linejoin="round" stroke-linecap="round"/>"#
        ));
    }
    Some(format!(
        r#"<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">{body}</svg>"#
    ))
}

pub struct Icons;

impl AssetSource for Icons {
    fn load(&self, path: &str) -> Result<Option<Cow<'static, [u8]>>> {
        let name = path.trim_start_matches("icons/").trim_end_matches(".svg");
        Ok(svg_of(name).map(|s| Cow::Owned(s.into_bytes())))
    }

    fn list(&self, _path: &str) -> Result<Vec<SharedString>> {
        Ok(Vec::new())
    }
}

pub fn path(name: &str) -> SharedString {
    format!("icons/{name}.svg").into()
}
