//! Appends everything logged through the `log` facade (the spike's lines and the velopack crate's)
//! to `%TEMP%\ClaudeUsageTraySpike.log`. Every failure is ignored: logging must never stop the app.

use std::io::Write;
use std::path::PathBuf;

use windows::Win32::System::SystemInformation::GetLocalTime;

struct FileLogger;

impl log::Log for FileLogger {
    fn enabled(&self, metadata: &log::Metadata) -> bool {
        metadata.level() <= log::Level::Info
    }

    fn log(&self, record: &log::Record) {
        if !self.enabled(record.metadata()) {
            return;
        }
        // SAFETY: no arguments, returns a plain struct.
        let t = unsafe { GetLocalTime() };
        let line = format!(
            "{:04}-{:02}-{:02} {:02}:{:02}:{:02}.{:03} [{}] {} {}: {}\n",
            t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds,
            std::process::id(), record.level(), record.target(), record.args()
        );
        let dir = std::env::var_os("TEMP").map(PathBuf::from).unwrap_or_else(std::env::temp_dir);
        let file = std::fs::OpenOptions::new().create(true).append(true).open(dir.join("ClaudeUsageTraySpike.log"));
        if let Ok(mut file) = file {
            let _ = file.write_all(line.as_bytes());
        }
    }

    fn flush(&self) {}
}

pub fn init() {
    if log::set_logger(&FileLogger).is_ok() {
        log::set_max_level(log::LevelFilter::Info);
    }
    std::panic::set_hook(Box::new(|info| log::error!("panic: {info}")));
}
