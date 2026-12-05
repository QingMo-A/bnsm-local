use crate::launcher::{Launcher, ensure_path, read_json, write_atomic};
use anyhow::{Context, Result, ensure};
use serde::{Deserialize, Serialize, de::DeserializeOwned};
use serde_json::{Value, json};
use std::{
    env,
    ffi::OsStr,
    fs::{self, File},
    io::{self, Read},
    path::{Path, PathBuf},
    process::Child,
    time::Duration,
};
use tempfile::NamedTempFile;
use zip::{ZipWriter, write::SimpleFileOptions};

const LOOPBACK: &str = "http://127.0.0.1:58601";
const CONNECTION_SCRIPT: &str = include_str!("../../../WindowsPreview/ServerConnection.ps1");

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Connection {
    pub use_local: bool,
    pub host: String,
    pub directory_port: u16,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Health {
    process_id: u32,
    dedicated: bool,
    save_profile: Profile,
}

#[derive(Deserialize)]
struct Profile {
    directory: PathBuf,
}

#[derive(Debug, Deserialize, Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct Bot {
    pub uid: u32,
    pub name: String,
    pub level: u32,
    pub strength: String,
    pub style: String,
}

#[derive(Deserialize)]
struct BotReply {
    ok: bool,
    #[serde(default)]
    message: String,
    #[serde(default)]
    bots: Vec<Bot>,
}

pub const STRENGTHS: [(&str, &str); 4] = [
    ("casual", "休闲"),
    ("regular", "标准"),
    ("expert", "高手"),
    ("legend", "宗师"),
];
pub const STYLES: [(&str, &str); 5] = [
    ("balanced", "均衡"),
    ("burst", "爆发"),
    ("control", "控制"),
    ("sustain", "续航"),
    ("counter", "反制"),
];

pub fn connection_path(headless: bool, save_root: &Path) -> Result<PathBuf> {
    if headless {
        return Ok(save_root.join("connection.json"));
    }
    if let Some(custom) = env::var_os("BNSM_CONNECTION_FILE") {
        return Ok(std::path::absolute(PathBuf::from(custom))?);
    }
    let local = env::var_os("LOCALAPPDATA").context("找不到服务器设置所在目录。")?;
    Ok(PathBuf::from(local).join("BnsmLocalGameLauncher/connection.json"))
}

impl Launcher {
    pub fn connection(&self) -> Result<Connection> {
        let path = connection_path(false, &self.save_root()?)?;
        if !path.exists() {
            return Ok(Connection {
                use_local: true,
                host: String::new(),
                directory_port: 10101,
            });
        }
        read_json(&path)
    }

    pub fn settings(&self) -> Result<Child> {
        ensure!(self.installed(), "请先安装游戏。");
        let path = connection_path(false, &self.save_root()?)?;
        let entry = self.state_root().join("ConnectionSettings.ps1");
        fs::create_dir_all(self.state_root())?;
        ensure_path(&entry)?;
        let script = format!(
            "﻿param([string]$ConnectionFile)\n$ErrorActionPreference='Stop'\n{}\n[void](Show-BnsmConnectionSettings $ConnectionFile -SaveOnly)\n",
            CONNECTION_SCRIPT.trim_start_matches('\u{feff}')
        );
        write_atomic(&entry, script.as_bytes())?;
        self.script(&entry, &[OsStr::new("-ConnectionFile"), path.as_os_str()])
    }

    pub fn logs_folder(&self) -> Result<PathBuf> {
        let path = self.game_root().join("evidence");
        ensure_path(&path)?;
        fs::create_dir_all(&path)?;
        Ok(path)
    }

    pub fn export_logs(&self, output: &Path) -> Result<usize> {
        let directory = output.parent().context("请选择日志导出位置。")?;
        let mut temp = NamedTempFile::new_in(directory)?;
        let mut zip = ZipWriter::new(temp.as_file_mut());
        let options =
            SimpleFileOptions::default().compression_method(zip::CompressionMethod::Deflated);
        let sources = [
            (
                self.game_root().join("evidence"),
                "client",
                &[
                    "windows-client.log",
                    "local-game-server.stdout.log",
                    "local-game-server.stderr.log",
                ][..],
            ),
            (
                self.save_root()?.join("logs"),
                "server",
                &["server.log", "server.1.log", "server.2.log", "server.3.log"][..],
            ),
        ];
        let mut count = 0;
        for (path, prefix, names) in sources {
            for name in names {
                let source = path.join(name);
                if !source.is_file() {
                    continue;
                }
                ensure_path(&source)?;
                let mut file = File::open(source)?;
                let size = file.metadata()?.len();
                let limit = 8 * 1024 * 1024;
                if size > limit {
                    use std::io::{Seek, SeekFrom};
                    file.seek(SeekFrom::Start(size - limit))?;
                }
                zip.start_file(format!("{prefix}/{name}"), options)?;
                io::copy(&mut file.take(limit), &mut zip)?;
                count += 1;
            }
        }
        ensure!(count > 0, "暂无可导出的日志。");
        zip.finish()?;
        temp.persist(output).map_err(|error| error.error)?;
        Ok(count)
    }

    pub fn bots(&self) -> Result<Vec<Bot>> {
        self.bot_request("/debug/bots", None)
    }

    pub fn generate_bots(&self, count: u32, strength: &str) -> Result<Vec<Bot>> {
        self.bot_request(
            "/debug/bots/generate",
            Some(json!({ "count":count, "strength":strength })),
        )
    }

    pub fn configure_bot(&self, uid: u32, strength: &str, style: &str) -> Result<Vec<Bot>> {
        self.bot_request(
            "/debug/bots/configure",
            Some(json!({ "botUid":uid, "strength":strength, "style":style })),
        )
    }

    fn bot_request(&self, path: &str, body: Option<Value>) -> Result<Vec<Bot>> {
        ensure!(self.connection()?.use_local, "人机配置仅适用于本地服务端。");
        let agent = ureq::Agent::config_builder()
            .proxy(None)
            .max_redirects(0)
            .timeout_global(Some(Duration::from_secs(8)))
            .build()
            .new_agent();
        let health: Health = read_body(
            agent
                .get(format!("{LOOPBACK}/health"))
                .call()
                .context("请先启动本地游戏。")?,
        )?;
        ensure!(
            !health.dedicated
                && process_matches(health.process_id, &self.server_path()?)
                && same_workspace(&health.save_profile.directory, &self.save_root()?),
            "当前运行的是其他游戏目录或存档的服务端。"
        );
        let url = format!("{LOOPBACK}{path}");
        let reply: BotReply = match body {
            Some(body) => read_body(
                agent
                    .post(&url)
                    .content_type("application/json")
                    .send(body.to_string())?,
            )?,
            None => read_body(agent.get(&url).call()?)?,
        };
        ensure!(reply.ok, "{}", reply.message);
        Ok(reply.bots)
    }
}

fn read_body<T: DeserializeOwned>(mut response: ureq::http::Response<ureq::Body>) -> Result<T> {
    let mut data = Vec::new();
    response
        .body_mut()
        .as_reader()
        .take(8 * 1024 * 1024 + 1)
        .read_to_end(&mut data)?;
    ensure!(data.len() <= 8 * 1024 * 1024, "本地服务端返回的数据过大。");
    Ok(serde_json::from_slice(&data)?)
}

fn same_workspace(profile: &Path, workspace: &Path) -> bool {
    let normalized = |path: &Path| {
        fs::canonicalize(path)
            .ok()
            .map(|value| value.to_string_lossy().to_lowercase())
    };
    match (normalized(profile), normalized(workspace)) {
        (Some(profile), Some(root)) => Path::new(&profile).starts_with(Path::new(&root)),
        _ => false,
    }
}

#[cfg(windows)]
fn process_matches(pid: u32, expected: &Path) -> bool {
    use windows_sys::Win32::{
        Foundation::CloseHandle,
        System::Threading::{
            OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION, QueryFullProcessImageNameW,
        },
    };
    let mut buffer = vec![0u16; 32768];
    let mut len = buffer.len() as u32;
    let ok = unsafe {
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if process.is_null() {
            return false;
        }
        let ok = QueryFullProcessImageNameW(process, 0, buffer.as_mut_ptr(), &mut len);
        CloseHandle(process);
        ok != 0
    };
    ok && same_workspace(
        Path::new(&String::from_utf16_lossy(&buffer[..len as usize])),
        expected,
    )
}

#[cfg(not(windows))]
fn process_matches(_: u32, _: &Path) -> bool {
    false
}
