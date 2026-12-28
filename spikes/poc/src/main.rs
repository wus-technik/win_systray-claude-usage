// A tray app has no console. Not for the test harness, which reports on one.
#![cfg_attr(not(test), windows_subsystem = "windows")]

mod icon;
mod instance;
mod logger;
mod popup;
mod ring;
mod toast;
mod update;

use std::cell::{Cell, RefCell};
use std::sync::Arc;
use std::time::Duration;

use slint::winit_030::winit::platform::windows::WindowAttributesExtWindows;
use tray_icon::menu::{Menu, MenuEvent, MenuId, MenuItem};
use tray_icon::{Icon, MouseButton, MouseButtonState, TrayIcon, TrayIconBuilder, TrayIconEvent};
use velopack::VelopackAsset;
use windows::Win32::System::SystemInformation::GetLocalTime;
use windows::Win32::UI::WindowsAndMessaging::{GetSystemMetrics, SM_CXSMICON};

use icon::Shape;
use ring::{ring_for, Ring};

slint::include_modules!();

const RING_STABLE: &str = "ring-stable";
const RING_BETA: &str = "ring-beta";
const CHECK: &str = "check";
const RESTART: &str = "restart";
const QUIT: &str = "quit";
const TEST_WAKEUP: &str = "test-wakeup";
const TEST_TOAST: &str = "test-toast";
const TEST_GLYPHS: &str = "test-glyphs";

/// Shape and fill of the four icons.
const ICONS: [(Shape, f32); 4] =
    [(Shape::Circle, 0.25), (Shape::Circle, 0.5), (Shape::RoundedSquare, 0.75), (Shape::RoundedSquare, 1.0)];
const GLYPHS: [char; 3] = ['5', '7', '—'];
const TICK: Duration = Duration::from_secs(30);
/// How long after the popup lost focus a click on an icon still counts as the one that closed it.
const SAME_CLICK: Duration = Duration::from_millis(300);

/// Outcome of the last check under the current ring.
enum Status {
    Unchecked,
    Staged(VelopackAsset),
    UpToDate,
    Failed,
}

/// All state lives on the UI thread; the worker only gets a `Ring` and posts its result back.
struct App {
    /// The first one carries the menu and the version/ring/status tooltip.
    icons: [TrayIcon; 4],
    icon_size: u32,
    glyph: usize,
    ticks: u32,
    timer: slint::Timer,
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
        self.set_tooltip(0, self.tooltip());
    }

    fn set_tooltip(&self, index: usize, text: String) {
        if let Err(e) = self.icons[index].set_tooltip(Some(text)) {
            log::error!("setting the tooltip of icon {} failed: {e}", index + 1);
        }
    }

    fn cycle_glyphs(&mut self) {
        self.glyph = (self.glyph + 1) % GLYPHS.len();
        for (index, tray) in self.icons.iter().enumerate() {
            let result = icon_image(index, self.glyph, self.icon_size)
                .map_err(|e| e.to_string())
                .and_then(|image| tray.set_icon(Some(image)).map_err(|e| e.to_string()));
            if let Err(e) = result {
                log::error!("re-rendering icon {} failed: {e}", index + 1);
            }
        }
        log::info!("glyph is now {}", GLYPHS[self.glyph]);
    }

    fn tick(&mut self) {
        self.ticks += 1;
        log::info!("timer tick {}", self.ticks);
        self.set_tooltip(2, format!("spike 3 · rounded square · timer {}", self.ticks));
    }

    fn woken(&mut self) {
        // SAFETY: no arguments, returns a plain struct.
        let t = unsafe { GetLocalTime() };
        log::info!("worker wake-up received");
        self.set_tooltip(1, format!("spike 2 · circle · woken {:02}:{:02}:{:02}", t.wHour, t.wMinute, t.wSecond));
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

/// Removes the tray icons. Has to happen before any exit, or dead icons stay behind.
fn remove_tray() {
    popup::close("exiting");
    toast::forget_all();
    drop(APP.take());
}

thread_local! {
    /// Set on button down, when this click is the one that closes the popup.
    static CLICK_CLOSES: Cell<bool> = const { Cell::new(false) };
}

/// A left click toggles the popup. The button going down may take the focus, and so close the
/// popup, before the button comes up; `CLICK_CLOSES` keeps that release from reopening it.
fn on_tray(event: TrayIconEvent) {
    match event {
        TrayIconEvent::Click { button: MouseButton::Left, button_state: MouseButtonState::Down, .. }
        | TrayIconEvent::DoubleClick { button: MouseButton::Left, .. } => {
            CLICK_CLOSES.set(popup::is_open() || popup::lost_focus_within(SAME_CLICK));
        }
        TrayIconEvent::Click { button: MouseButton::Left, button_state: MouseButtonState::Up, .. } => {
            if CLICK_CLOSES.take() {
                popup::close("icon clicked");
            } else {
                popup::open_at_cursor("icon click");
            }
        }
        _ => {}
    }
}

fn wake_up_later() {
    std::thread::spawn(|| {
        std::thread::sleep(Duration::from_secs(2));
        if let Err(e) = slint::invoke_from_event_loop(|| with_app(App::woken)) {
            log::error!("posting the wake-up failed: {e}");
        }
    });
}

fn test_toast() {
    toast::show("Spike toast", "Click to open the popup.", || popup::open_at_cursor("toast click"));
}

fn on_menu(id: MenuId) {
    match id.0.as_str() {
        RING_STABLE => with_app(|app| app.choose(false)),
        RING_BETA => with_app(|app| app.choose(true)),
        CHECK => with_app(App::start_check),
        RESTART => restart_to_update(),
        TEST_WAKEUP => wake_up_later(),
        TEST_TOAST => test_toast(),
        TEST_GLYPHS => with_app(App::cycle_glyphs),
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
            log::info!("updater launched, removing the icons and exiting");
            remove_tray();
            std::process::exit(0);
        }
        Err(e) => log::error!("apply failed: {e} ({e:?})"),
    }
}

fn tray_menu(dev: bool) -> tray_icon::menu::Result<Menu> {
    let item = |id: &str, text: &str| MenuItem::with_id(id, text, true, None);
    Menu::with_items(&[
        &item(RING_STABLE, "Ring: stable"),
        &item(RING_BETA, "Ring: beta"),
        &item(CHECK, "Check and stage"),
        &item(RESTART, "Restart to update"),
        &item(TEST_WAKEUP, "Test: worker wake-up"),
        // The toast identity belongs to the installed app.
        &MenuItem::with_id(TEST_TOAST, "Test: toast", !dev, None),
        &item(TEST_GLYPHS, "Test: cycle glyphs"),
        &item(QUIT, "Quit"),
    ])
}

fn icon_image(index: usize, glyph: usize, size: u32) -> Result<Icon, tray_icon::BadIcon> {
    let (shape, fill) = ICONS[index];
    Icon::from_rgba(icon::render(GLYPHS[glyph], fill, shape, size), size, size)
}

/// Four independent icons; only the first has a menu, and it opens on the right button only.
fn tray_icons(size: u32, dev: bool) -> Result<[TrayIcon; 4], Box<dyn std::error::Error>> {
    let tooltips = [
        "spike 1 · circle",
        "spike 2 · circle · not woken",
        "spike 3 · rounded square · timer 0",
        "spike 4 · rounded square",
    ];
    let build = |index: usize| -> Result<TrayIcon, Box<dyn std::error::Error>> {
        let mut builder = TrayIconBuilder::new()
            .with_icon(icon_image(index, 0, size)?)
            .with_tooltip(tooltips[index])
            .with_menu_on_left_click(false);
        if index == 0 {
            builder = builder.with_menu(Box::new(tray_menu(dev)?));
        }
        Ok(builder.build()?)
    };
    Ok([build(0)?, build(1)?, build(2)?, build(3)?])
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

    // Before anything else touches Slint. The popup is the only window: keep it off the taskbar.
    slint::BackendSelector::new()
        .backend_name("winit".into())
        .with_winit_window_attributes_hook(|attributes| attributes.with_skip_taskbar(true))
        .select()?;

    // SAFETY: no preconditions.
    let icon_size = unsafe { GetSystemMetrics(SM_CXSMICON) }.max(16) as u32;
    log::info!("tray icon size {icon_size} px");
    let app = App {
        icons: tray_icons(icon_size, dev)?,
        icon_size,
        glyph: 0,
        ticks: 0,
        timer: slint::Timer::default(),
        version,
        installed_channel,
        use_beta: None,
        checking: false,
        status: Status::Unchecked,
    };
    app.refresh();
    app.timer.start(slint::TimerMode::Repeated, TICK, || with_app(App::tick));
    APP.set(Some(app));

    // Posted rather than handled in place, so nothing runs inside the tray's window procedure.
    MenuEvent::set_event_handler(Some(Arc::new(|event: MenuEvent| {
        if let Err(e) = slint::invoke_from_event_loop(move || on_menu(event.id)) {
            log::error!("posting a menu click failed: {e}");
        }
    })));
    TrayIconEvent::set_event_handler(Some(|event: TrayIconEvent| {
        // Mouse movement over an icon is of no interest.
        if matches!(event, TrayIconEvent::Click { .. } | TrayIconEvent::DoubleClick { .. }) {
            if let Err(e) = slint::invoke_from_event_loop(move || on_tray(event)) {
                log::error!("posting an icon click failed: {e}");
            }
        }
    }));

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
