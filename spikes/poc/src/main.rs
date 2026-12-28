slint::include_modules!();

fn main() {
    velopack::VelopackApp::build().run();
    println!("{}", env!("CARGO_PKG_VERSION"));
}
