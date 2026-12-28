//! Port of `UpdateRing.For` (src/ClaudeUsageTray/Core/UpdateRing.cs).

const STABLE_CHANNEL: &str = "win";
const BETA_CHANNEL: &str = "win-beta";

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Ring {
    pub channel: &'static str,
    /// Only the GitHub source has a use for this; the spike's directory source ignores it.
    #[allow(dead_code)]
    pub include_prereleases: bool,
    pub allow_version_downgrade: bool,
}

pub fn ring_for(use_beta: Option<bool>, installed_channel: Option<&str>) -> Ring {
    let on_beta = installed_channel.is_some_and(|c| c.trim().eq_ignore_ascii_case(BETA_CHANNEL));
    let use_beta = use_beta.unwrap_or(on_beta);
    Ring {
        channel: if use_beta { BETA_CHANNEL } else { STABLE_CHANNEL },
        include_prereleases: use_beta,
        allow_version_downgrade: !use_beta && on_beta,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn unset_on_stable_install_is_stable() {
        assert_eq!(ring_for(None, Some("win")), Ring { channel: "win", include_prereleases: false, allow_version_downgrade: false });
    }

    #[test]
    fn unset_on_beta_install_follows_the_installed_channel() {
        assert_eq!(ring_for(None, Some("win-beta")), Ring { channel: "win-beta", include_prereleases: true, allow_version_downgrade: false });
    }

    #[test]
    fn opting_out_on_a_beta_install_allows_the_downgrade() {
        assert_eq!(ring_for(Some(false), Some("win-beta")), Ring { channel: "win", include_prereleases: false, allow_version_downgrade: true });
    }

    #[test]
    fn opting_in_never_allows_a_downgrade() {
        assert_eq!(ring_for(Some(true), Some("win")), Ring { channel: "win-beta", include_prereleases: true, allow_version_downgrade: false });
    }

    #[test]
    fn channel_match_ignores_case_and_whitespace_and_none_is_stable() {
        assert!(ring_for(None, Some(" WIN-BETA ")).include_prereleases);
        assert_eq!(ring_for(None, None).channel, "win");
    }
}
