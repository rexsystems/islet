//! Sizes and colours shared with the Windows build.

use gpui::{rgba, Rgba};

pub const WIDE: f32 = 540.0;
pub const SMALL: f32 = 260.0;
pub const BAR: f32 = 40.0;
pub const LANE: f32 = 200.0;
pub const LYRIC_PILL: f32 = 440.0;

pub const AMBER: Rgba = Rgba { r: 1.0, g: 0xB5 as f32 / 255.0, b: 0x47 as f32 / 255.0, a: 1.0 };

pub fn ink() -> Rgba {
    rgba(0xF7F7F5FF)
}
pub fn dim() -> Rgba {
    rgba(0xD6D6DEFF)
}
pub fn surface() -> Rgba {
    rgba(0x0B0B0DFF)
}
pub fn card() -> Rgba {
    rgba(0xFFFFFF16)
}
pub fn raised() -> Rgba {
    rgba(0xFFFFFF24)
}
pub fn hover() -> Rgba {
    rgba(0xFFFFFF55)
}

pub fn with_alpha(c: Rgba, a: f32) -> Rgba {
    Rgba { a, ..c }
}

/// Moves `from` towards `to` by `t` (0..1), channel by channel.
pub fn mix(from: Rgba, to: Rgba, t: f32) -> Rgba {
    Rgba {
        r: from.r + (to.r - from.r) * t,
        g: from.g + (to.g - from.g) * t,
        b: from.b + (to.b - from.b) * t,
        a: from.a + (to.a - from.a) * t,
    }
}
