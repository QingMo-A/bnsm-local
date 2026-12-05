#![cfg_attr(windows, windows_subsystem = "windows")]

mod catalog;
mod launcher;
mod management;
mod package;
mod publish;
#[cfg(windows)]
mod ui;

use anyhow::{Context, Result, bail};
use launcher::Launcher;
use std::{
    env,
    ffi::OsString,
    path::{Path, PathBuf},
    process::ExitCode,
};

fn installed_root() -> Result<PathBuf> {
    let exe = env::current_exe()?;
    Ok(exe.parent().context("找不到启动器的安装目录。")?.to_owned())
}

fn perform(args: &[OsString]) -> Result<()> {
    match args {
        [action, key] if action == "keygen" => {
            println!("{}", publish::keygen(Path::new(key))?);
            return Ok(());
        }
        [action, plan, root, feed, key] if action == "publish" => {
            println!(
                "{}",
                publish::publish(
                    Path::new(plan),
                    Path::new(root),
                    Path::new(feed),
                    Path::new(key)
                )?
            );
            return Ok(());
        }
        [action, feed, output, config] if action == "bundle" => {
            let config: catalog::Config = launcher::read_json(Path::new(config))?;
            package::bundle(Path::new(feed), Path::new(output), &config.public_key, None)?;
            return Ok(());
        }
        [action, feed, baseline, output, config] if action == "delta" => {
            let config: catalog::Config = launcher::read_json(Path::new(config))?;
            package::bundle(
                Path::new(feed),
                Path::new(output),
                &config.public_key,
                Some(Path::new(baseline)),
            )?;
            return Ok(());
        }
        _ => (),
    }
    let root = installed_root()?;
    let (root, args) = match args {
        [flag, extra, tail @ ..] if flag == "--root" => (PathBuf::from(extra), tail),
        args => (root, args),
    };
    let launcher = Launcher::new(root)?;
    match args {
        [] => {
            #[cfg(windows)]
            return ui::run(launcher, None);
            #[cfg(not(windows))]
            bail!("图形启动器需要 Windows。");
        }
        #[cfg(windows)]
        [path]
            if Path::new(path)
                .extension()
                .is_some_and(|ext| ext.eq_ignore_ascii_case("zip")) =>
        {
            ui::run(launcher, Some(Path::new(path)))?
        }
        [action] if action == "check" => println!("{}", serde_json::to_string(&launcher.check()?)?),
        [action] if action == "update" => {
            let bytes = launcher.update(|status| eprintln!("{status}"))?;
            println!("{}", serde_json::json!({"downloadedBytes":bytes}));
        }
        [action, path] if action == "inspect" => println!(
            "{}",
            serde_json::to_string(&launcher.inspect_package(Path::new(path))?)?
        ),
        [action, path] if action == "apply" => {
            let bytes =
                launcher.apply_package(Path::new(path), None, |status| eprintln!("{status}"))?;
            println!("{}", serde_json::json!({"downloadedBytes":bytes}));
        }
        [action] if action == "mods" => {
            println!("{}", serde_json::to_string(&launcher.installed_mods()?)?)
        }
        [action, path] if action == "import-mod" => println!(
            "{}",
            serde_json::to_string(&launcher.manage_mod("import", None, Some(Path::new(path)))?)?
        ),
        [action, id, operation] if action == "mod" => {
            let change = operation.to_str().context("模组操作无效。")?;
            anyhow::ensure!(
                matches!(change, "enable" | "disable" | "remove"),
                "模组操作无效。"
            );
            println!(
                "{}",
                serde_json::to_string(&launcher.manage_mod(change, id.to_str(), None)?)?
            );
        }
        [action] if action == "bots" => println!("{}", serde_json::to_string(&launcher.bots()?)?),
        [action, count, strength] if action == "generate-bots" => println!(
            "{}",
            serde_json::to_string(&launcher.generate_bots(
                count.to_str().context("数量无效。")?.parse()?,
                strength.to_str().context("强度无效。")?
            )?)?
        ),
        [action, id, strength, style] if action == "configure-bot" => println!(
            "{}",
            serde_json::to_string(&launcher.configure_bot(
                id.to_str().context("人机编号无效。")?.parse()?,
                strength.to_str().context("强度无效。")?,
                style.to_str().context("流派无效。")?
            )?)?
        ),
        [action, path] if action == "export-logs" => println!(
            "{}",
            serde_json::json!({"files":launcher.export_logs(&std::path::absolute(path)?)?})
        ),
        [action, id] if action == "content" => {
            let bytes = launcher
                .content(id.to_str().context("内容包编号无效。")?, |status| {
                    eprintln!("{status}")
                })?;
            println!("{}", serde_json::json!({"downloadedBytes":bytes}));
        }
        [action] if action == "play" => {
            launcher.play(false)?;
        }
        [action, flag] if action == "play" && flag == "--headless" => {
            anyhow::ensure!(
                env::var_os("BNSM_SAVE_ROOT").is_some(),
                "验证启动需要独立存档目录。"
            );
            anyhow::ensure!(launcher.play(true)?.wait()?.success(), "游戏启动验证失败。");
        }
        _ => bail!("用法：BnsmLauncher [--root 游戏目录] [check | update | content 编号 | play]"),
    }
    Ok(())
}

fn main() -> ExitCode {
    let args: Vec<_> = env::args_os().skip(1).collect();
    match perform(&args) {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            let text = format!("{error:#}");
            #[cfg(windows)]
            if args.is_empty() {
                ui::message(&text);
            }
            eprintln!("{text}");
            ExitCode::FAILURE
        }
    }
}
