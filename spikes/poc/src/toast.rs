//! One WinRT toast under the installed app's identity. Failures are logged, never fatal.

use std::cell::RefCell;
use std::sync::{Arc, Mutex};

use windows::core::HSTRING;
use windows::Data::Xml::Dom::XmlDocument;
use windows::Foundation::TypedEventHandler;
use windows::UI::Notifications::{ToastFailedEventArgs, ToastNotification, ToastNotificationManager};

/// The AUMID of the Start menu shortcut Velopack creates.
const APP_ID: &str = "velopack.WusTechnik.ClaudeUsageTray";
const KEPT: usize = 5;

thread_local! {
    /// A dropped toast object takes its click handler with it.
    static SHOWN: RefCell<Vec<ToastNotification>> = const { RefCell::new(Vec::new()) };
}

/// `on_click` runs on the event loop thread.
pub fn show(title: &str, body: &str, on_click: impl Fn() + Send + 'static) {
    match try_show(title, body, on_click) {
        Ok(toast) => {
            log::info!("toast shown as {APP_ID}");
            SHOWN.with_borrow_mut(|shown| {
                if shown.len() == KEPT {
                    shown.remove(0);
                }
                shown.push(toast);
            });
        }
        Err(e) => log::error!("toast failed: {e} ({e:?})"),
    }
}

/// Releases the kept toasts. Done before exit rather than during thread teardown.
pub fn forget_all() {
    drop(SHOWN.take());
}

fn try_show(title: &str, body: &str, on_click: impl Fn() + Send + 'static) -> windows::core::Result<ToastNotification> {
    let xml = XmlDocument::new()?;
    xml.LoadXml(&HSTRING::from(format!(
        r#"<toast><visual><binding template="ToastGeneric"><text>{}</text><text>{}</text></binding></visual></toast>"#,
        escape(title),
        escape(body)
    )))?;
    let toast = ToastNotification::CreateToastNotification(&xml)?;

    let on_click = Arc::new(Mutex::new(on_click));
    toast.Activated(&TypedEventHandler::new(move |_, _| {
        log::info!("toast clicked");
        let on_click = on_click.clone();
        let posted = slint::invoke_from_event_loop(move || {
            if let Ok(on_click) = on_click.lock() {
                on_click();
            }
        });
        if let Err(e) = posted {
            log::error!("posting the toast click failed: {e}");
        }
        Ok(())
    }))?;
    toast.Failed(&TypedEventHandler::new(|_, args: windows::core::Ref<ToastFailedEventArgs>| {
        let code = args.ok().and_then(|a| a.ErrorCode());
        log::error!("toast failed after showing: {code:?}");
        Ok(())
    }))?;

    let notifier = ToastNotificationManager::CreateToastNotifierWithId(&HSTRING::from(APP_ID))?;
    match notifier.Setting() {
        Ok(setting) => log::info!("toast notification setting: {} (0 is enabled)", setting.0),
        Err(e) => log::warn!("reading the toast notification setting failed: {e}"),
    }
    notifier.Show(&toast)?;
    Ok(toast)
}

fn escape(text: &str) -> String {
    text.replace('&', "&amp;").replace('<', "&lt;").replace('>', "&gt;")
}
