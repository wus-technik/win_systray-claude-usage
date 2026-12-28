//! The popup: one frameless window above the cursor that closes when it loses focus.
//! UI thread only. No borrow of `POPUP` is held across a call into Slint or Win32.

use std::cell::{Cell, RefCell};
use std::time::{Duration, Instant};

use slint::winit_030::winit::event::WindowEvent;
use slint::winit_030::winit::raw_window_handle::{HasWindowHandle, RawWindowHandle};
use slint::winit_030::{EventResult, WinitWindowAccessor};
use slint::{CloseRequestResponse, ComponentHandle, PhysicalPosition, PhysicalSize};
use windows::Win32::Foundation::{HWND, POINT, RECT};
use windows::Win32::Graphics::Gdi::{GetMonitorInfoW, MonitorFromPoint, MONITORINFO, MONITOR_DEFAULTTONEAREST};
use windows::Win32::UI::HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI};
use windows::Win32::UI::WindowsAndMessaging::{GetCursorPos, GetWindowRect, SetForegroundWindow};

use crate::PopupWindow;

const WIDTH: f32 = 320.0;
/// 60 rows of 22 px plus padding, in logical pixels; capped by the work area.
const CONTENT_HEIGHT: f32 = 60.0 * 22.0 + 16.0;
const GAP: f32 = 8.0;

thread_local! {
    /// The open popup and its generation, which keeps deferred work off a newer one.
    static POPUP: RefCell<Option<(u32, PopupWindow)>> = const { RefCell::new(None) };
    static GENERATION: Cell<u32> = const { Cell::new(0) };
    static FOCUS_LOST: Cell<Option<Instant>> = const { Cell::new(None) };
}

pub fn is_open() -> bool {
    POPUP.with_borrow(Option::is_some)
}

/// True if a popup lost focus less than `window` ago.
pub fn lost_focus_within(window: Duration) -> bool {
    FOCUS_LOST.get().is_some_and(|at| at.elapsed() < window)
}

pub fn close(reason: &str) {
    if let Some((generation, popup)) = POPUP.take() {
        log::info!("popup {generation} closed: {reason}");
        if let Err(e) = popup.hide() {
            log::error!("hiding the popup failed: {e}");
        }
    }
}

/// Closes on the next turn of the event loop: the caller is inside the window's own event handler.
fn close_later(generation: u32, reason: &'static str) {
    let posted = slint::invoke_from_event_loop(move || {
        if POPUP.with_borrow(|p| p.as_ref().is_some_and(|(g, _)| *g == generation)) {
            close(reason);
        }
    });
    if let Err(e) = posted {
        log::error!("posting the popup close failed: {e}");
    }
}

pub fn open_at_cursor(why: &str) {
    let mut cursor = POINT::default();
    // SAFETY: writes into a local.
    if let Err(e) = unsafe { GetCursorPos(&mut cursor) } {
        log::error!("reading the cursor position failed: {e}");
        return;
    }
    open(cursor, why);
}

fn open(cursor: POINT, why: &str) {
    close("replaced by a new one");
    let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
    let (mut dpi_x, mut dpi_y) = (96u32, 96u32);
    // SAFETY: the out pointers are locals, `info.cbSize` is set.
    unsafe {
        let monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
        if !GetMonitorInfoW(monitor, &mut info).as_bool() {
            log::error!("reading the monitor's work area failed");
            return;
        }
        if let Err(e) = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, &mut dpi_x, &mut dpi_y) {
            log::error!("reading the monitor's DPI failed: {e}");
        }
    }
    let scale = dpi_x as f32 / 96.0;
    let work = info.rcWork;
    let (position, size) = place(cursor, work, scale);

    let popup = match PopupWindow::new() {
        Ok(popup) => popup,
        Err(e) => {
            log::error!("creating the popup failed: {e}");
            return;
        }
    };
    let generation = GENERATION.get() + 1;
    GENERATION.set(generation);
    log::info!(
        "popup {generation} opened ({why}): cursor {},{}, work area {}, scale {scale}, requested {}",
        cursor.x,
        cursor.y,
        describe(work),
        describe(RECT { left: position.x, top: position.y, right: position.x + size.width as i32, bottom: position.y + size.height as i32 }),
    );

    let mut focused_once = false;
    popup.window().on_winit_window_event(move |_, event| {
        if let WindowEvent::Focused(focused) = event {
            log::info!("popup {generation} focus: {focused}");
            if *focused {
                focused_once = true;
            } else if focused_once {
                FOCUS_LOST.set(Some(Instant::now()));
                close_later(generation, "focus lost");
            }
        }
        EventResult::Propagate
    });
    popup.window().on_close_requested(move || {
        close_later(generation, "close requested");
        CloseRequestResponse::KeepWindowShown
    });
    popup.window().set_size(size);
    popup.window().set_position(position);
    if let Err(e) = popup.show() {
        log::error!("showing the popup failed: {e}");
        return;
    }
    POPUP.set(Some((generation, popup)));
    // The native window may only exist after another turn of the event loop.
    slint::Timer::single_shot(Duration::from_millis(50), move || activate(generation));
}

/// Takes the focus, so that losing it can close the popup, and logs where the window ended up.
fn activate(generation: u32) {
    let hwnd = POPUP.with_borrow(|p| {
        let (_, popup) = p.as_ref().filter(|(g, _)| *g == generation)?;
        popup.window().with_winit_window(|w| match w.window_handle().map(|h| h.as_raw()) {
            Ok(RawWindowHandle::Win32(h)) => Some(HWND(h.hwnd.get() as *mut _)),
            _ => None,
        })?
    });
    let Some(hwnd) = hwnd else {
        log::warn!("popup {generation}: no native window to activate (closed already, or not created)");
        return;
    };
    let mut rect = RECT::default();
    // SAFETY: `hwnd` belongs to the popup, which this thread owns; `rect` is a local.
    unsafe {
        let foreground = SetForegroundWindow(hwnd).as_bool();
        match GetWindowRect(hwnd, &mut rect) {
            Ok(()) => log::info!("popup {generation} window rectangle {}, foreground {foreground}", describe(rect)),
            Err(e) => log::error!("reading the popup rectangle failed: {e}"),
        }
    }
}

/// Centred above the cursor, at most 90 % of the work area high, clamped into the work area.
fn place(cursor: POINT, work: RECT, scale: f32) -> (PhysicalPosition, PhysicalSize) {
    let (work_width, work_height) = (work.right - work.left, work.bottom - work.top);
    let width = ((WIDTH * scale).round() as i32).min(work_width);
    let height = ((CONTENT_HEIGHT * scale).round() as i32).min(work_height * 9 / 10);
    let x = (cursor.x - width / 2).min(work.right - width).max(work.left);
    let y = (cursor.y - height - (GAP * scale) as i32).min(work.bottom - height).max(work.top);
    (PhysicalPosition::new(x, y), PhysicalSize::new(width as u32, height as u32))
}

fn describe(r: RECT) -> String {
    format!("{},{} {}x{}", r.left, r.top, r.right - r.left, r.bottom - r.top)
}
