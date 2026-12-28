//! The Velopack side: a local directory feed, one check-and-download, one apply.

use std::path::PathBuf;

use velopack::locator::{auto_locate_app_manifest, LocationContext};
use velopack::sources::FileSource;
use velopack::{Error, UpdateCheck, UpdateManager, UpdateOptions, VelopackAsset};

use crate::ring::Ring;

/// The rehearsal feed, the only place updates are read from. Never created by the app.
pub fn feed_dir() -> PathBuf {
    let local = std::env::var_os("LOCALAPPDATA").expect("LOCALAPPDATA is set");
    PathBuf::from(local).join("ClaudeUsageTrayRehearsal").join("feed")
}

/// The running version and installed channel. Outside an install: the crate version and `None`.
pub fn installation() -> (String, Option<String>) {
    let version = UpdateManager::new(FileSource::new(feed_dir()), None, None)
        .map(|m| m.get_current_version_as_string())
        .unwrap_or_else(|_| env!("CARGO_PKG_VERSION").to_string());
    let channel = auto_locate_app_manifest(LocationContext::FromCurrentExe)
        .ok()
        .map(|l| l.get_manifest_channel())
        .filter(|c| !c.is_empty());
    (version, channel)
}

fn manager(ring: Ring) -> Result<UpdateManager, Error> {
    let options = UpdateOptions {
        ExplicitChannel: Some(ring.channel.to_string()),
        AllowVersionDowngrade: ring.allow_version_downgrade,
        ..Default::default()
    };
    UpdateManager::new(FileSource::new(feed_dir()), Some(options), None)
}

/// Blocking. `Ok(Some)` is the asset just downloaded, `Ok(None)` means up to date.
pub fn check_and_download(ring: Ring) -> Result<Option<VelopackAsset>, Error> {
    let fail = |stage: &str, e: Error| {
        log::error!("{stage} failed on channel {}: {e} ({e:?})", ring.channel);
        e
    };
    log::info!(
        "check: channel {}, allow downgrade {}, feed {}",
        ring.channel,
        ring.allow_version_downgrade,
        feed_dir().display()
    );
    let manager = manager(ring).map_err(|e| fail("creating the update manager", e))?;
    let info = match manager.check_for_updates().map_err(|e| fail("check", e))? {
        UpdateCheck::UpdateAvailable(info) => info,
        UpdateCheck::NoUpdateAvailable => {
            log::info!("check result: no update available");
            return Ok(None);
        }
        UpdateCheck::RemoteIsEmpty => {
            log::info!("check result: remote feed is empty");
            return Ok(None);
        }
    };
    let asset = info.TargetFullRelease.clone();
    log::info!(
        "check result: {} available ({}), downgrade {}",
        asset.Version,
        asset.FileName,
        info.IsDowngrade
    );
    manager.download_updates(&info, None).map_err(|e| fail("download", e))?;
    log::info!("download result: {} staged", asset.FileName);
    Ok(Some(asset))
}

/// Starts `Update.exe`, which waits for this process to end, applies exactly `asset` and restarts.
/// The caller has to exit on `Ok`.
pub fn apply(ring: Ring, asset: &VelopackAsset) -> Result<(), Error> {
    log::info!("apply: asset {asset:?}");
    manager(ring)?.wait_exit_then_apply_updates(asset, false, true, Vec::<String>::new())
}
