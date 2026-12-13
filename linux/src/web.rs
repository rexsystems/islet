//! Everything Islet asks of the outside: lyrics from lrclib.net, and Tarn and Azalea on this computer.

use std::time::Duration;

use serde_json::Value;

const AGENT: &str = concat!("Islet/", env!("CARGO_PKG_VERSION"), " (https://github.com/rexsystems/islet)");

fn agent() -> ureq::Agent {
    ureq::Agent::config_builder()
        .timeout_global(Some(Duration::from_secs(8)))
        .max_redirects(0) // a token must never follow a redirect
        .http_status_as_error(true)
        .user_agent(AGENT)
        .build()
        .new_agent()
}

/// None when the server cannot be reached or says no.
pub fn get(url: &str, header: Option<(&str, &str)>) -> Option<Value> {
    let mut request = agent().get(url);
    if let Some((name, value)) = header {
        request = request.header(name, value);
    }
    request.call().ok()?.body_mut().with_config().limit(8 * 1024 * 1024).read_json().ok()
}

pub fn post(url: &str, header: Option<(&str, &str)>, body: &Value) -> Option<String> {
    let mut request = agent().post(url);
    if let Some((name, value)) = header {
        request = request.header(name, value);
    }
    request.send_json(body).ok()?.body_mut().read_to_string().ok()
}

pub fn bytes(url: &str) -> Option<Vec<u8>> {
    agent().get(url).call().ok()?.body_mut().with_config().limit(16 * 1024 * 1024).read_to_vec().ok()
}

pub fn text(v: &Value, key: &str) -> String {
    match v.get(key) {
        Some(Value::String(s)) => s.clone(),
        Some(Value::Null) | None => String::new(),
        Some(other) => other.to_string(),
    }
}

pub fn flag(v: &Value, key: &str) -> bool {
    v.get(key).and_then(Value::as_bool).unwrap_or(false)
}
