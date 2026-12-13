// Some distributions ship libxkbcommon-x11.so.0 without the unversioned link that the linker looks
// for unless the -devel package is installed. Point the linker at a private link in that case.
fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    let dirs = ["/usr/lib64", "/usr/lib", "/usr/lib/x86_64-linux-gnu", "/usr/lib/aarch64-linux-gnu"];
    if dirs.iter().any(|d| std::path::Path::new(d).join("libxkbcommon-x11.so").exists()) {
        return;
    }
    let Some(found) = dirs.iter().map(|d| std::path::Path::new(d).join("libxkbcommon-x11.so.0")).find(|p| p.exists()) else {
        return;
    };
    let out = std::path::PathBuf::from(std::env::var("OUT_DIR").unwrap()).join("links");
    let _ = std::fs::create_dir_all(&out);
    let link = out.join("libxkbcommon-x11.so");
    let _ = std::fs::remove_file(&link);
    #[cfg(unix)]
    let _ = std::os::unix::fs::symlink(found, &link);
    println!("cargo:rustc-link-search=native={}", out.display());
}
