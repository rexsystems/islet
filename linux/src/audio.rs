//! The default output through the PulseAudio protocol (PipeWire answers it through pipewire-pulse):
//! volume and mute, and the sound level split into frequency bands for the equalizer.
//!
//! The level comes from the output's monitor, analysed in memory as it arrives. Nothing is
//! stored or sent anywhere, and the stream only exists while something is playing.

use std::ffi::CString;
use std::io::BufReader;
use std::os::unix::net::UnixStream;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::time::{Duration, Instant};

use pulseaudio::protocol::{self, Command};
use rustfft::{num_complex::Complex, FftPlanner};

pub const BANDS: usize = 16;

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Volume {
    /// 1.0 is 100%; can go above with boosting.
    pub level: f32,
    pub muted: bool,
}

#[derive(Clone, Debug, Default)]
pub struct Levels {
    /// 0..1 per band, low to high frequencies.
    pub bands: [f32; BANDS],
    /// 0..1, the loudest sample of the last block.
    pub peak: f32,
    pub at: Option<Instant>,
}

pub enum Control {
    Change(f32),
    ToggleMute,
}

pub struct Audio {
    pub levels: Arc<Mutex<Levels>>,
    /// Set while something plays, so the monitor stream only runs then.
    pub want_levels: Arc<AtomicBool>,
    pub control: mpsc::Sender<Control>,
}

/// A plain request/reply connection, used from one thread.
struct Raw {
    sock: BufReader<UnixStream>,
    version: u16,
    seq: u32,
}

impl Raw {
    fn open(name: &str) -> anyhow::Result<Raw> {
        let path = pulseaudio::socket_path_from_env().ok_or_else(|| anyhow::anyhow!("no PulseAudio socket"))?;
        let mut sock = BufReader::new(UnixStream::connect(path)?);
        let cookie = pulseaudio::cookie_path_from_env().and_then(|p| std::fs::read(p).ok()).unwrap_or_default();
        let auth = protocol::AuthParams { version: protocol::MAX_VERSION, supports_shm: false, supports_memfd: false, cookie };
        protocol::write_command_message(sock.get_mut(), 0, &Command::Auth(auth), protocol::MAX_VERSION)?;
        let (_, reply) = protocol::read_reply_message::<protocol::AuthReply>(&mut sock, protocol::MAX_VERSION)?;
        let version = protocol::MAX_VERSION.min(reply.version);
        let mut props = protocol::Props::new();
        props.set(protocol::Prop::ApplicationName, CString::new(name).unwrap());
        props.set(protocol::Prop::ApplicationId, CString::new("islet").unwrap());
        protocol::write_command_message(sock.get_mut(), 1, &Command::SetClientName(props), version)?;
        let _ = protocol::read_reply_message::<protocol::SetClientNameReply>(&mut sock, version)?;
        Ok(Raw { sock, version, seq: 2 })
    }

    fn send(&mut self, command: &Command) -> anyhow::Result<u32> {
        self.seq += 1;
        protocol::write_command_message(self.sock.get_mut(), self.seq, command, self.version)?;
        Ok(self.seq)
    }

    fn sink(&mut self) -> anyhow::Result<protocol::SinkInfo> {
        self.send(&Command::GetSinkInfo(protocol::GetSinkInfo {
            index: None,
            name: Some(protocol::DEFAULT_SINK.to_owned()),
        }))?;
        Ok(protocol::read_reply_message::<protocol::SinkInfo>(&mut self.sock, self.version)?.1)
    }

    fn ack(&mut self, command: &Command) -> anyhow::Result<()> {
        self.send(command)?;
        protocol::read_ack_message(&mut self.sock)?;
        Ok(())
    }
}

fn volume_of(sink: &protocol::SinkInfo) -> Volume {
    let channels = sink.cvolume.channels();
    let loudest = channels.iter().map(|v| v.as_u32()).max().unwrap_or(0);
    Volume { level: loudest as f32 / protocol::Volume::NORM.as_u32() as f32, muted: sink.muted }
}

/// Starts the threads. `changed` is called with every new volume, including the first one.
pub fn start(changed: impl Fn(Volume) + Send + 'static) -> Audio {
    let levels = Arc::new(Mutex::new(Levels::default()));
    let want_levels = Arc::new(AtomicBool::new(false));
    let (control, controls) = mpsc::channel::<Control>();
    let (sink_moved, sink_moves) = mpsc::channel::<()>();

    // Volume: an event connection wakes a query connection, which also applies the buttons.
    std::thread::Builder::new()
        .name("islet-volume".into())
        .spawn(move || {
            let (wake, woken) = mpsc::channel::<()>();
            let controls = Arc::new(Mutex::new(controls));
            loop {
                let wake = wake.clone();
                std::thread::spawn(move || {
                    let Ok(mut events) = Raw::open("Islet events") else { return };
                    if events.ack(&Command::Subscribe(protocol::SubscriptionMask::SINK | protocol::SubscriptionMask::SERVER)).is_err() {
                        return;
                    }
                    while protocol::read_command_message(&mut events.sock, events.version).is_ok() {
                        if wake.send(()).is_err() {
                            return;
                        }
                    }
                    let _ = wake.send(());
                });
                if let Ok(mut query) = Raw::open("Islet") {
                    let mut last: Option<(Volume, String)> = None;
                    'live: loop {
                        let Ok(sink) = query.sink() else { break };
                        let now = (volume_of(&sink), sink.name.to_string_lossy().into_owned());
                        if last.as_ref().map(|l| &l.1) != Some(&now.1) {
                            let _ = sink_moved.send(());
                        }
                        if last.as_ref() != Some(&now) {
                            changed(now.0);
                        }
                        last = Some(now);
                        // Wait for an event or a button, whichever is first.
                        loop {
                            if let Ok(c) = controls.lock().unwrap().try_recv() {
                                let Ok(sink) = query.sink() else { break 'live };
                                let channels = sink.cvolume.channels().len().max(1) as u8;
                                let result = match c {
                                    Control::ToggleMute => query.ack(&Command::SetSinkMute(protocol::SetDeviceMuteParams {
                                        device_index: Some(sink.index),
                                        device_name: None,
                                        mute: !sink.muted,
                                    })),
                                    Control::Change(step) => {
                                        let level = (volume_of(&sink).level + step).clamp(0.0, 1.0);
                                        let raw = protocol::Volume::from_u32_clamped((level * protocol::Volume::NORM.as_u32() as f32).round() as u32);
                                        let mut cv = protocol::ChannelVolume::empty();
                                        for _ in 0..channels {
                                            cv.push(raw);
                                        }
                                        query.ack(&Command::SetSinkVolume(protocol::SetDeviceVolumeParams {
                                            device_index: Some(sink.index),
                                            device_name: None,
                                            volume: cv,
                                        }))
                                    }
                                };
                                if result.is_err() {
                                    break 'live;
                                }
                                continue 'live;
                            }
                            match woken.recv_timeout(Duration::from_millis(80)) {
                                Ok(()) => {
                                    while woken.try_recv().is_ok() {}
                                    continue 'live;
                                }
                                Err(mpsc::RecvTimeoutError::Timeout) => {}
                                Err(mpsc::RecvTimeoutError::Disconnected) => break 'live,
                            }
                        }
                    }
                }
                std::thread::sleep(Duration::from_secs(3));
            }
        })
        .ok();

    let shared = levels.clone();
    let want = want_levels.clone();
    std::thread::Builder::new()
        .name("islet-levels".into())
        .spawn(move || meter(shared, want, sink_moves))
        .ok();

    Audio { levels, want_levels, control }
}

/// Runs the monitor stream while it is wanted, and restarts it when the default output changes.
fn meter(levels: Arc<Mutex<Levels>>, want: Arc<AtomicBool>, sink_moves: mpsc::Receiver<()>) {
    use futures::executor::block_on;
    let mut client: Option<pulseaudio::Client> = None;
    let mut stream: Option<pulseaudio::RecordStream> = None;
    loop {
        let moved = sink_moves.try_iter().count() > 0;
        let wanted = want.load(Ordering::Relaxed);
        if stream.is_some() && (!wanted || moved) {
            if let Some(s) = stream.take() {
                let _ = block_on(s.delete());
            }
            *levels.lock().unwrap() = Levels::default();
        }
        if stream.is_none() && wanted {
            if client.is_none() {
                client = pulseaudio::Client::from_env(c"Islet equalizer").ok();
            }
            if let Some(c) = &client {
                match block_on(open_monitor(c, levels.clone())) {
                    Ok(s) => stream = Some(s),
                    Err(_) => {
                        client = None;
                        std::thread::sleep(Duration::from_secs(2));
                    }
                }
            }
        }
        std::thread::sleep(Duration::from_millis(250));
    }
}

const RATE: u32 = 44_100;
const SIZE: usize = 2048;
const HOP: usize = 1024;

async fn open_monitor(client: &pulseaudio::Client, levels: Arc<Mutex<Levels>>) -> anyhow::Result<pulseaudio::RecordStream> {
    let sink = client.sink_info_by_name(protocol::DEFAULT_SINK.to_owned()).await?;
    let source = sink.monitor_source_index.ok_or_else(|| anyhow::anyhow!("the output has no monitor"))?;
    let params = protocol::RecordStreamParams {
        source_index: Some(source),
        sample_spec: protocol::SampleSpec { format: protocol::SampleFormat::Float32Le, channels: 2, sample_rate: RATE },
        channel_map: protocol::ChannelMap::stereo(),
        buffer_attr: protocol::stream::BufferAttr {
            max_length: u32::MAX,
            fragment_size: (HOP * 2 * 4) as u32,
            ..Default::default()
        },
        flags: protocol::stream::StreamFlags { adjust_latency: true, no_inhibit_auto_suspend: true, ..Default::default() },
        ..Default::default()
    };

    let mut ring: Vec<f32> = Vec::with_capacity(SIZE * 2);
    let mut fft = FftPlanner::<f32>::new();
    let plan = fft.plan_fft_forward(SIZE);
    let window: Vec<f32> = (0..SIZE).map(|i| 0.5 - 0.5 * (2.0 * std::f32::consts::PI * i as f32 / SIZE as f32).cos()).collect();
    let edges = band_edges();
    let mut carry: Vec<u8> = Vec::new();
    let sink = move |data: &[u8]| {
        carry.extend_from_slice(data);
        let whole = carry.len() / 8 * 8;
        for frame in carry[..whole].as_chunks::<8>().0 {
            let l = f32::from_le_bytes(frame[0..4].try_into().unwrap());
            let r = f32::from_le_bytes(frame[4..8].try_into().unwrap());
            ring.push((l + r) * 0.5);
        }
        carry.drain(..whole);
        while ring.len() >= SIZE {
            let block = &ring[..SIZE];
            let peak = block.iter().fold(0.0f32, |m, s| m.max(s.abs()));
            let mut buf: Vec<Complex<f32>> = block.iter().zip(&window).map(|(s, w)| Complex::new(s * w, 0.0)).collect();
            plan.process(&mut buf);
            let mut bands = [0.0f32; BANDS];
            for (b, pair) in edges.windows(2).enumerate() {
                let (lo, hi) = (pair[0], pair[1].max(pair[0] + 1));
                let energy: f32 = buf[lo..hi].iter().map(|c| c.norm_sqr()).sum::<f32>() / (hi - lo) as f32;
                // Power in dB, mapped from about -60..0 dB to 0..1.
                let db = 10.0 * (energy.max(1e-12)).log10() - 20.0 * (SIZE as f32 / 4.0).log10();
                bands[b] = ((db + 60.0) / 60.0).clamp(0.0, 1.0);
            }
            if let Ok(mut l) = levels.lock() {
                l.bands = bands;
                l.peak = peak.min(1.0);
                l.at = Some(Instant::now());
            }
            ring.drain(..HOP);
        }
    };
    let stream = client.create_record_stream(params, sink).await?;
    Ok(stream)
}

/// FFT bin edges for log-spaced bands from 50 Hz to 14 kHz.
fn band_edges() -> Vec<usize> {
    let (lo, hi) = (50.0f32, 14_000.0f32);
    (0..=BANDS)
        .map(|i| {
            let f = lo * (hi / lo).powf(i as f32 / BANDS as f32);
            ((f / RATE as f32 * SIZE as f32).round() as usize).clamp(1, SIZE / 2)
        })
        .collect()
}
