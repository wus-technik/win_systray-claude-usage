//! Single instance through a named mutex, existence-based like the .NET app's `SingleInstance`.

use windows::core::HSTRING;
use windows::Win32::Foundation::{CloseHandle, GetLastError, ERROR_ALREADY_EXISTS, HANDLE};
use windows::Win32::System::Threading::CreateMutexW;

pub fn mutex_name(dev: bool) -> &'static str {
    if dev {
        r"Local\WusTechnik.ClaudeUsageTray.Spike"
    } else {
        r"Local\WusTechnik.ClaudeUsageTray"
    }
}

pub struct Guard(HANDLE);

impl Drop for Guard {
    fn drop(&mut self) {
        // SAFETY: the handle came from CreateMutexW and is closed only here.
        let _ = unsafe { CloseHandle(self.0) };
    }
}

/// `None` when the name is already taken, or the mutex cannot be opened at all.
pub fn try_acquire(name: &str) -> Option<Guard> {
    let name = HSTRING::from(name);
    // SAFETY: the name outlives the call; GetLastError directly follows it.
    let (guard, existed) = unsafe {
        let handle = CreateMutexW(None, false, &name).ok()?;
        (Guard(handle), GetLastError() == ERROR_ALREADY_EXISTS)
    };
    (!existed).then_some(guard)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn packaged_runs_use_the_real_mutex_and_dev_runs_do_not() {
        assert_eq!(mutex_name(false), r"Local\WusTechnik.ClaudeUsageTray");
        assert_eq!(mutex_name(true), r"Local\WusTechnik.ClaudeUsageTray.Spike");
    }

    #[test]
    fn a_second_acquire_of_the_same_name_fails_while_the_first_is_held() {
        let name = r"Local\WusTechnik.ClaudeUsageTray.SpikeTest";
        let first = try_acquire(name);
        assert!(first.is_some());
        assert!(try_acquire(name).is_none());
        drop(first);
        assert!(try_acquire(name).is_some());
    }
}
