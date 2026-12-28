// A tray app has no console. Not for the test harness, which reports on one.
#![cfg_attr(not(test), windows_subsystem = "windows")]

mod instance;
mod logger;
mod ring;
mod update;

use std::cell::RefCell;
use std::sync::Arc;

use tray_icon::menu::{Menu, MenuEvent, MenuId, MenuItem};
use tray_icon::{Icon, TrayIcon, TrayIconBuilder};
use velopack::VelopackAsset;

use ring::{ring_for, Ring};

slint::include_modules!();

const RING_STABLE: &str = "ring-stable";
const RING_BETA: &str = "ring-beta";
const CHECK: &str = "check";
const RESTART: &str = "restart";
const QUIT: &str = "quit";

/// Outcome of the last check under the current ring.
enum Status {
    Unchecked,
    Staged(VelopackAsset),
    UpToDate,
    Failed,
}

/// All state lives on the UI thread; the worker only gets a `Ring` and posts its result back.
struct App {
    tray: TrayIcon,
    version: String,
    installed_channel: Option<String>,
    /// The ring choice, never persisted.
    use_beta: Option<bool>,
    checking: bool,
    status: Status,
}

impl App {
    fn ring(&self) -> Ring {
        ring_for(self.use_beta, self.installed_channel.as_deref())
    }

    fn tooltip(&self) -> String {
        let mut text = self.version.clone();
        if let Some(channel) = &self.installed_channel {
            text += &format!(" · {channel}");
        }
        text += &format!(" · ring {}", self.ring().channel);
        match &self.status {
            Status::Unchecked => {}
            Status::Staged(asset) => text += &format!(" · staged {}", asset.Version),
            Status::UpToDate => text += " · up to date",
            Status::Failed => text += " · check failed",
        }
        text
    }

    fn refresh(&self) {
        if let Err(e) = self.tray.set_tooltip(Some(self.tooltip())) {
            log::error!("setting the tooltip failed: {e}");
        }
    }

    fn choose(&mut self, use_beta: bool) {
        self.use_beta = Some(use_beta);
        self.status = Status::Unchecked;
        log::info!("ring choice: {:?}", self.ring());
        self.refresh();
    }

    fn start_check(&mut self) {
        // One at a time: the download takes an exclusive lock on the packages directory.
        if self.checking {
            log::info!("check ignored: one is already running");
            return;
        }
        self.checking = true;
        self.status = Status::Unchecked;
        self.refresh();
        let ring = self.ring();
        std::thread::spawn(move || {
            let result = update::check_and_download(ring);
            if let Err(e) = slint::invoke_from_event_loop(move || with_app(|app| app.finish_check(ring, result))) {
                log::error!("posting the check result failed: {e}");
            }
        });
    }

    fn finish_check(&mut self, ring: Ring, result: Result<Option<VelopackAsset>, velopack::Error>) {
        self.checking = false;
        if ring != self.ring() {
            log::info!("check result discarded: the ring changed from {} to {}", ring.channel, self.ring().channel);
            return;
        }
        self.status = match result {
            Ok(Some(asset)) => Status::Staged(asset),
            Ok(None) => Status::UpToDate,
            Err(_) => Status::Failed, // logged by the worker
        };
        self.refresh();
    }
}

thread_local! {
    static APP: RefCell<Option<App>> = const { RefCell::new(None) };
}

fn with_app(f: impl FnOnce(&mut App)) {
    APP.with_borrow_mut(|app| {
        if let Some(app) = app {
            f(app);
        }
    });
}

/// Removes the tray icon. Has to happen before any exit, or a dead icon stays behind.
fn remove_tray() {
    drop(APP.take());
}

fn on_menu(id: MenuId) {
    match id.0.as_str() {
        RING_STABLE => with_app(|app| app.choose(false)),
        RING_BETA => with_app(|app| app.choose(true)),
        CHECK => with_app(App::start_check),
        RESTART => restart_to_update(),
        QUIT => {
            log::info!("quit");
            remove_tray();
            if let Err(e) = slint::quit_event_loop() {
                log::error!("quitting the event loop failed: {e}");
            }
        }
        other => log::warn!("unknown menu entry: {other}"),
    }
}

fn restart_to_update() {
    let mut staged = None;
    with_app(|app| match &app.status {
        Status::Staged(asset) => staged = Some((app.ring(), asset.clone())),
        _ => log::info!("restart to update ignored: nothing is staged"),
    });
    let Some((ring, asset)) = staged else { return };
    match update::apply(ring, &asset) {
        Ok(()) => {
            remove_tray();
            std::process::exit(0);
        }
        Err(e) => log::error!("apply failed: {e} ({e:?})"),
    }
}

fn tray_menu() -> tray_icon::menu::Result<Menu> {
    let item = |id: &str, text: &str| MenuItem::with_id(id, text, true, None);
    Menu::with_items(&[
        &item(RING_STABLE, "Ring: stable"),
        &item(RING_BETA, "Ring: beta"),
        &item(CHECK, "Check and stage"),
        &item(RESTART, "Restart to update"),
        &item(QUIT, "Quit"),
    ])
}

/// A plain orange square, so it cannot be mistaken for the real tray's badges.
fn tray_image() -> Result<Icon, tray_icon::BadIcon> {
    Icon::from_rgba([255, 128, 0, 255].repeat(32 * 32), 32, 32)
}

fn run() -> Result<(), Box<dyn std::error::Error>> {
    let (version, installed_channel) = update::installation();
    let dev = std::env::var("CUT_SPIKE_DEV").is_ok_and(|v| v == "1");
    log::info!(
        "start: version {version}, installed channel {}, dev {dev}",
        installed_channel.as_deref().unwrap_or("none")
    );

    let Some(_instance) = instance::try_acquire(instance::mutex_name(dev)) else {
        log::info!("another instance is running, exiting");
        return Ok(());
    };

    let tray = TrayIconBuilder::new()
        .with_menu(Box::new(tray_menu()?))
        .with_icon(tray_image()?)
        .build()?;
    let app = App {
        tray,
        version,
        installed_channel,
        use_beta: None,
        checking: false,
        status: Status::Unchecked,
    };
    app.refresh();
    APP.set(Some(app));

    // Posted rather than handled in place, so nothing runs inside the tray's window procedure.
    MenuEvent::set_event_handler(Some(Arc::new(|event: MenuEvent| {
        if let Err(e) = slint::invoke_from_event_loop(move || on_menu(event.id)) {
            log::error!("posting a menu click failed: {e}");
        }
    })));

    let result = slint::run_event_loop_until_quit();
    remove_tray();
    Ok(result?)
}

fn main() {
    logger::init();
    velopack::VelopackApp::build().run();
    if let Err(e) = run() {
        log::error!("startup failed: {e}");
        std::process::exit(1);
    }
}
