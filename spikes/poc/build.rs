use std::{env, fs, path::Path, process::Command};

// No XML declaration: winresource indents every manifest line, and a declaration must be at byte 0.
const MANIFEST: &str = r#"<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
  <dependency>
    <dependentAssembly>
      <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
        processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/>
    </dependentAssembly>
  </dependency>
</assembly>
"#;

fn main() {
    slint_build::compile("ui/popup.slint").expect("compile ui/popup.slint");

    let icon = "../../src/ClaudeUsageTray/app.ico";
    println!("cargo:rerun-if-changed=build.rs");
    println!("cargo:rerun-if-changed={icon}");
    // The version resource is filled from the CARGO_PKG_* values.
    winresource::WindowsResource::new()
        .set_icon(icon)
        .set_manifest(MANIFEST)
        .compile()
        .expect("embed Windows resources");

    if env::var("CARGO_CFG_TARGET_ENV").as_deref() == Ok("gnu") {
        drop_toolchain_manifest();
    }
}

// Some MinGW distributions make gcc link their own default-manifest.o. It collides with ours
// ("multiple non-default manifests") and ld then leaves .rsrc unmerged. gcc takes the first file of
// that name on its search path, so an empty object in a -B directory replaces it.
fn drop_toolchain_manifest() {
    let out = env::var("OUT_DIR").unwrap();
    let source = Path::new(&out).join("empty.c");
    fs::write(&source, "").expect("write empty.c");
    let status = Command::new("gcc")
        .arg("-c")
        .arg(&source)
        .arg("-o")
        .arg(Path::new(&out).join("default-manifest.o"))
        .status()
        .expect("run gcc");
    assert!(status.success(), "gcc could not build the empty default-manifest.o");
    println!("cargo:rustc-link-arg=-B{out}/");
}
