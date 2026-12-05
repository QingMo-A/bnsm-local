use std::{env, fs, path::PathBuf};

fn main() {
    if env::var("CARGO_CFG_TARGET_OS").as_deref() != Ok("windows") {
        return;
    }
    let out = PathBuf::from(env::var_os("OUT_DIR").expect("missing OUT_DIR"));
    let default_icon = PathBuf::from("../../Project/Assets/Editor/BnsmGameIcon.png");
    let supplied_icon = env::var_os("BNSM_LAUNCHER_ICON").map(PathBuf::from);
    let source = supplied_icon.as_ref().unwrap_or(&default_icon);
    println!("cargo:rerun-if-env-changed=BNSM_LAUNCHER_ICON");
    if supplied_icon.is_none() && !source.is_file() {
        return;
    }
    println!("cargo:rerun-if-changed={}", source.display());
    let png = fs::read(source).expect("read the game icon");
    assert!(
        png.len() >= 24 && png.starts_with(b"\x89PNG\r\n\x1a\n"),
        "requires a PNG"
    );
    assert_eq!(
        &png[16..24],
        [0, 0, 1, 0, 0, 0, 1, 0],
        "requires a 256×256 PNG"
    );
    let mut icon = vec![0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 1, 0, 32, 0];
    icon.extend_from_slice(&(png.len() as u32).to_le_bytes());
    icon.extend_from_slice(&22_u32.to_le_bytes());
    icon.extend_from_slice(&png);
    let ico = out.join("BnsmGameIcon.ico");
    fs::write(&ico, icon).expect("write the Windows icon");
    let resource = out.join("Launcher.rc");
    let ico = ico.to_string_lossy().replace('\\', "\\\\");
    fs::write(&resource, format!("101 ICON \"{ico}\"\n")).expect("write the launcher resource");
    embed_resource::compile(resource, embed_resource::NONE)
        .manifest_required()
        .expect("compile the launcher icon");
}
