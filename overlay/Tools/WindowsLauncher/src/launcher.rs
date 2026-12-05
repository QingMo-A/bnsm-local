use crate::catalog::{
    CATALOG, Catalog, Config, Content, Entry, MAX_CATALOG, Object, Program, content_identity,
    hash_file, is_reparse, parse_signed, relative,
};
use crate::package::{self, UpdateArchive};
use anyhow::{Context, Result, ensure};
use flate2::read::GzDecoder;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::{
    collections::{BTreeMap, BTreeSet},
    env,
    ffi::OsStr,
    fs::{self, File, OpenOptions},
    io::{self, Read, Write},
    path::{Path, PathBuf},
    process::{Child, Command},
    time::Duration,
};
use tempfile::{Builder, NamedTempFile};

pub const CONFIG_FILE: &str = "LauncherConfig.json";
const WORKSPACE: &str = "LocalWorkspace.json";
const PLAYER: &str = "BnsmLocal.exe";
const SERVER: &str = "Bnsm.LocalServer.exe";
const LAUNCH_SCRIPT: &str = "Start-RecoveryGame.ps1";
const PORTRAIT_LAYOUT: &str = "BnsmLocal_Data/StreamingAssets/PortraitLayouts.json";

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct Workspace {
    client_path: String,
    server_path: String,
    #[serde(default)]
    retired_client_paths: Vec<String>,
    #[serde(default)]
    launcher_revision: u64,
    #[serde(default, skip_serializing_if = "String::is_empty")]
    launcher_title: String,
    #[serde(flatten)]
    rest: BTreeMap<String, serde_json::Value>,
}

impl Default for Workspace {
    fn default() -> Self {
        Self {
            client_path: format!("UnityRebuilt/WindowsBuild-Latest/{PLAYER}"),
            server_path: format!("LocalServer/WindowsLatest/{SERVER}"),
            retired_client_paths: Vec::new(),
            launcher_revision: 0,
            launcher_title: String::new(),
            rest: BTreeMap::new(),
        }
    }
}

#[derive(Debug, Clone, Deserialize)]
struct ModList {
    mods: Vec<InstalledMod>,
}

#[derive(Debug, Clone, Deserialize, Serialize)]
pub struct InstalledMod {
    pub id: String,
    pub name: String,
    pub version: u32,
    pub enabled: bool,
}

#[derive(Debug, Clone, Serialize)]
pub struct ContentStatus {
    pub id: String,
    pub title: String,
    pub version: u32,
    pub installed: Option<u32>,
    pub enabled: bool,
    pub available: bool,
    pub requires_program_update: bool,
    pub bytes: u64,
}

#[derive(Debug, Clone, Serialize)]
pub struct Status {
    pub installed: String,
    pub program: Option<String>,
    pub program_revision: Option<u64>,
    pub program_files: usize,
    pub program_bytes: u64,
    pub program_update: bool,
    pub contents: Vec<ContentStatus>,
    pub content_error: Option<String>,
}

#[derive(Clone)]
pub struct Launcher {
    home: PathBuf,
    root: PathBuf,
    state: PathBuf,
}

#[derive(Debug, Clone, Serialize)]
pub struct PackageStatus {
    pub title: String,
    pub kind: &'static str,
    pub needed_bytes: u64,
    pub needed_files: usize,
    pub issue: Option<String>,
    pub fingerprint: String,
}

struct Location {
    location: String,
    root: PathBuf,
    http: ureq::Agent,
}

enum Feed {
    Location(Location),
    Archive(UpdateArchive),
}

impl Feed {
    fn read_into(&self, name: &str, max: u64, out: &mut dyn Write) -> Result<u64> {
        match self {
            Self::Location(location) => location.read_into(name, max, out),
            Self::Archive(archive) => archive.read(name, max, out),
        }
    }
}

impl Location {
    fn new(root: &Path, location: String) -> Result<Self> {
        ensure!(
            !location.trim().is_empty() && !location.chars().any(char::is_control),
            "更新源地址无效。"
        );
        if location.contains("://") {
            let local_http = location
                .strip_prefix("http://127.0.0.1:")
                .is_some_and(|value| {
                    let authority = value.split('/').next().unwrap_or_default();
                    authority.parse::<u16>().is_ok_and(|port| port != 0)
                });
            ensure!(
                location.starts_with("https://") || local_http,
                "远程更新源应使用 HTTPS。"
            );
            ensure!(
                !location.contains(['?', '#'])
                    && !location.split('/').nth(2).unwrap_or("").contains('@'),
                "请填写更新源目录地址。"
            );
        }
        let http = ureq::Agent::config_builder()
            .timeout_connect(Some(Duration::from_secs(12)))
            .timeout_recv_body(Some(Duration::from_secs(30 * 60)))
            .max_redirects(0)
            .build()
            .new_agent();
        Ok(Self {
            location,
            root: root.to_owned(),
            http,
        })
    }

    fn read_into(&self, name: &str, max: u64, out: &mut dyn Write) -> Result<u64> {
        let path = relative(name)?;
        if self.location.contains("://") {
            let url = format!("{}/{}", self.location.trim_end_matches('/'), name);
            let mut response = self
                .http
                .get(&url)
                .call()
                .with_context(|| format!("无法读取更新源中的 {name}"))?;
            ensure!(
                response.status().as_u16() == 200,
                "更新源返回了意外的状态码。"
            );
            let mut reader = response.body_mut().as_reader().take(max + 1);
            let size = io::copy(&mut reader, out)?;
            ensure!(size <= max, "客户端下载的文件大于清单记录。");
            return Ok(size);
        }
        let path = self.root.join(&self.location).join(path);
        let mut reader = File::open(&path)
            .with_context(|| format!("更新源缺少 {}", path.display()))?
            .take(max + 1);
        let size = io::copy(&mut reader, out)?;
        ensure!(size <= max, "更新源的文件大于清单记录。");
        Ok(size)
    }
}

#[derive(Default)]
struct Plan {
    reuse: BTreeMap<String, PathBuf>,
    needed: BTreeSet<String>,
    bytes: u64,
    differs: bool,
}

pub fn write_atomic(path: &Path, data: &[u8]) -> Result<()> {
    let folder = path.parent().context("找不到文件的上级目录。")?;
    let mut file = NamedTempFile::new_in(folder)?;
    file.write_all(data)?;
    file.as_file().sync_all()?;
    file.persist(path).map_err(|e| e.error)?;
    Ok(())
}

pub(crate) fn read_json<T: for<'de> Deserialize<'de>>(path: &Path) -> Result<T> {
    let bytes = fs::read(path).with_context(|| format!("无法读取 {}", path.display()))?;
    Ok(serde_json::from_slice(
        bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes),
    )?)
}

pub(crate) fn ensure_path(path: &Path) -> Result<()> {
    // Paths are under directories owned by the game installation. Reject
    // junctions and symlinks before reading or linking existing copies.
    for parent in path.ancestors() {
        match fs::symlink_metadata(parent) {
            Ok(info) => ensure!(
                !is_reparse(&info),
                "更新路径包含重解析点：{}",
                parent.display()
            ),
            Err(e) if e.kind() == io::ErrorKind::NotFound => (),
            Err(e) => return Err(e.into()),
        }
    }
    Ok(())
}

fn matches_file(path: &Path, object: &Object) -> Result<bool> {
    match fs::symlink_metadata(path) {
        Ok(meta) if meta.is_file() && !is_reparse(&meta) && meta.len() == object.size => {
            ensure_path(path)?;
            Ok(hash_file(path)? == object.sha256)
        }
        Ok(_) => Ok(false),
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(false),
        Err(e) => Err(e.into()),
    }
}

impl Launcher {
    pub fn new(root: PathBuf) -> Result<Self> {
        let home = std::path::absolute(root)?;
        let root = if home.join(LAUNCH_SCRIPT).is_file() {
            home.clone()
        } else {
            home.join("Game")
        };
        let state = home.join(".bnsm-launcher");
        ensure_path(&state)?;
        ensure_path(&root)?;
        Ok(Self { home, root, state })
    }

    pub fn installed(&self) -> bool {
        self.root.join(LAUNCH_SCRIPT).is_file()
    }

    pub fn game_root(&self) -> &Path {
        &self.root
    }

    pub fn state_root(&self) -> &Path {
        &self.state
    }

    fn lock(&self) -> Result<File> {
        fs::create_dir_all(&self.state)?;
        let file = OpenOptions::new()
            .write(true)
            .create(true)
            .truncate(false)
            .open(self.state.join("update.lock"))?;
        file.try_lock()
            .map_err(|_| anyhow::anyhow!("另一个启动器正在处理更新，请稍后重试。"))?;
        Ok(file)
    }

    fn workspace(&self) -> Result<Workspace> {
        let path = self.root.join(WORKSPACE);
        if path.exists() {
            read_json(&path)
        } else {
            Ok(Workspace::default())
        }
    }

    pub fn titles(&self) -> Result<String> {
        if !self.installed() {
            return Ok("尚未安装".to_owned());
        }
        let workspace = self.workspace()?;
        Ok(if workspace.launcher_title.is_empty() {
            "本机游戏".to_owned()
        } else {
            workspace.launcher_title
        })
    }

    fn workspace_program_path(&self, path: &str, expected: &str) -> Result<PathBuf> {
        let full = self.root.join(relative(&path.replace('\\', "/"))?);
        ensure!(
            full.file_name()
                .is_some_and(|v| v.eq_ignore_ascii_case(expected)),
            "已安装程序路径无效。"
        );
        ensure_path(&full)?;
        Ok(full)
    }

    fn source(&self) -> Result<(Feed, Catalog)> {
        let config = self.config()?;
        let feed = Feed::Location(Location::new(&self.home, config.feed)?);
        let (catalog, _) = Self::signed_catalog(&feed, &config.public_key)?;
        Ok((feed, catalog))
    }

    fn config(&self) -> Result<Config> {
        read_json(&self.home.join(CONFIG_FILE))
    }

    fn signed_catalog(feed: &Feed, key: &str) -> Result<(Catalog, String)> {
        let mut bytes = Vec::new();
        feed.read_into(CATALOG, MAX_CATALOG, &mut bytes)?;
        Ok((
            parse_signed(&bytes, key)?,
            hex::encode(Sha256::digest(&bytes)),
        ))
    }

    fn cache_path(&self, object: &Object) -> PathBuf {
        self.state.join("objects").join(object.name())
    }

    fn unpack(&self, input: &Path, out: &mut dyn Write, object: &Object) -> Result<()> {
        let file = File::open(input)?;
        ensure!(
            file.metadata()?.len() == object.transfer_size,
            "更新对象的下载长度不匹配。"
        );
        let reader: Box<dyn Read> = if object.gzip {
            Box::new(GzDecoder::new(file))
        } else {
            Box::new(file)
        };
        let mut limited = reader.take(object.size + 1);
        let mut hash = Sha256::new();
        let mut length = 0u64;
        let mut buffer = [0u8; 64 * 1024];
        loop {
            let count = limited.read(&mut buffer)?;
            if count == 0 {
                break;
            }
            length += count as u64;
            ensure!(length <= object.size, "更新对象的原始长度不匹配。");
            hash.update(&buffer[..count]);
            out.write_all(&buffer[..count])?;
        }
        ensure!(
            length == object.size && hex::encode(hash.finalize()) == object.sha256,
            "更新对象的 SHA-256 校验失败。"
        );
        Ok(())
    }

    fn cached(&self, object: &Object) -> Result<bool> {
        let path = self.cache_path(object);
        if !path.is_file() {
            return Ok(false);
        }
        ensure_path(&path)?;
        if self.unpack(&path, &mut io::sink(), object).is_ok() {
            return Ok(true);
        }
        fs::remove_file(path)?;
        Ok(false)
    }

    fn fetch(&self, feed: &Feed, object: &Object) -> Result<(PathBuf, u64)> {
        let target = self.cache_path(object);
        if self.cached(object)? {
            return Ok((target, 0));
        }
        let folder = target.parent().context("更新缓存路径无效。")?;
        ensure_path(folder)?;
        fs::create_dir_all(folder)?;
        let mut file = NamedTempFile::new_in(folder)?;
        let received = feed.read_into(
            &format!("objects/{}", object.name()),
            object.transfer_size,
            file.as_file_mut(),
        )?;
        file.as_file_mut().flush()?;
        self.unpack(file.path(), &mut io::sink(), object)?;
        file.persist(&target).map_err(|e| e.error)?;
        Ok((target, received))
    }

    fn plan(&self, workspace: &Workspace, program: &Program) -> Result<Plan> {
        let client = self.workspace_program_path(&workspace.client_path, PLAYER)?;
        let server = self.workspace_program_path(&workspace.server_path, SERVER)?;
        let mut plan = Plan::default();
        let mut verified = BTreeSet::new();
        for entry in &program.files {
            let (component, path) = entry.path.split_once('/').context("程序文件路径无效。")?;
            let active = if component == "client" {
                &client
            } else {
                &server
            };
            let source = active.parent().unwrap().join(relative(path)?);
            if matches_file(&source, &entry.object)? {
                plan.reuse.insert(entry.path.clone(), source);
            } else {
                plan.differs = true;
                let name = format!("objects/{}", entry.object.name());
                if verified.insert(name.clone()) && !self.cached(&entry.object)? {
                    plan.needed.insert(name);
                    plan.bytes = plan
                        .bytes
                        .checked_add(entry.object.transfer_size)
                        .context("程序下载体积无效。")?;
                }
            }
        }
        Ok(plan)
    }

    pub fn check(&self) -> Result<Status> {
        let _lock = self.lock()?;
        ensure!(self.installed(), "请先安装游戏完整包。");
        let (_, catalog) = self.source()?;
        let workspace = self.workspace()?;
        let (program, revision, files, bytes, update) = if let Some(program) = catalog.program {
            if program.revision < workspace.launcher_revision {
                (None, None, 0, 0, false)
            } else {
                let plan = self.plan(&workspace, &program)?;
                (
                    Some(program.title),
                    Some(program.revision),
                    plan.needed.len(),
                    plan.bytes,
                    plan.differs || program.revision > workspace.launcher_revision,
                )
            }
        } else {
            (None, None, 0, 0, false)
        };
        let (installed, content_error) = if catalog.contents.is_empty() {
            (Vec::new(), None)
        } else {
            match self.mods(&workspace) {
                Ok(installed) => (installed, None),
                Err(error) => (Vec::new(), Some(error.to_string())),
            }
        };
        let contents = catalog
            .contents
            .into_iter()
            .map(|item| {
                let current = installed.iter().find(|m| m.id == item.id);
                Ok(ContentStatus {
                    id: item.id,
                    title: item.title,
                    version: item.version,
                    installed: current.map(|m| m.version),
                    enabled: current.is_some_and(|m| m.enabled),
                    available: content_error.is_none()
                        && workspace.launcher_revision >= item.minimum_revision
                        && current.is_none_or(|m| m.version < item.version),
                    requires_program_update: workspace.launcher_revision < item.minimum_revision,
                    bytes: if self.cached(&item.object)? {
                        0
                    } else {
                        item.object.transfer_size
                    },
                })
            })
            .collect::<Result<Vec<_>>>()?;
        Ok(Status {
            installed: if workspace.launcher_title.is_empty() {
                "本机游戏".to_owned()
            } else {
                workspace.launcher_title
            },
            program,
            program_revision: revision,
            program_files: files,
            program_bytes: bytes,
            program_update: update,
            contents,
            content_error,
        })
    }

    pub fn update(&self, mut progress: impl FnMut(String)) -> Result<u64> {
        let _lock = self.lock()?;
        let (feed, catalog) = self.source()?;
        let program = catalog.program.context("当前更新源只有内容包。")?;
        ensure!(self.installed(), "请先安装游戏完整包。");
        progress("正在核对已有文件…".to_owned());
        let plan = self.plan(&self.workspace()?, &program)?;
        self.activate(&feed, program, plan, progress)
    }

    pub fn inspect_package(&self, file: &Path) -> Result<PackageStatus> {
        let _lock = self.lock()?;
        let config = self.config()?;
        if let Some(archive) = UpdateArchive::new(file)? {
            let feed = Feed::Archive(archive);
            let (catalog, fingerprint) = Self::signed_catalog(&feed, &config.public_key)?;
            let program = catalog
                .program
                .context("此 ZIP 只有内容包，请在「模组」中管理。")?;
            let workspace = self.workspace()?;
            let plan = self.plan(&workspace, &program)?;
            let Feed::Archive(archive) = &feed else {
                unreachable!()
            };
            let full = program
                .files
                .iter()
                .all(|entry| archive.has(&format!("objects/{}", entry.object.name())));
            let issue = self.archive_issue(archive, &program, &workspace, &plan);
            Ok(PackageStatus {
                title: program.title,
                kind: if full { "全量更新" } else { "差量补丁" },
                needed_bytes: plan.bytes,
                needed_files: plan.needed.len(),
                issue,
                fingerprint,
            })
        } else {
            let (_, fingerprint) = package::open_base(file, config.base_archive_sha256.as_deref())?;
            Ok(PackageStatus {
                title: "游戏完整包".to_owned(),
                kind: "完整安装",
                needed_bytes: fs::metadata(file)?.len(),
                needed_files: 0,
                issue: (self.installed() || self.root.exists())
                    .then(|| "当前目录已有游戏。请使用签名全量更新包或差量补丁。".to_owned()),
                fingerprint,
            })
        }
    }

    fn archive_issue(
        &self,
        archive: &UpdateArchive,
        program: &Program,
        workspace: &Workspace,
        plan: &Plan,
    ) -> Option<String> {
        if !self.installed() {
            return Some("请先安装游戏完整包。".to_owned());
        }
        if program.revision < workspace.launcher_revision {
            return Some("这个包早于已安装版本。".to_owned());
        }
        let missing = plan.needed.iter().filter(|name| !archive.has(name)).count();
        if missing > 0 {
            return Some(format!(
                "包内缺少 {missing} 个文件。请先安装前置版本或使用全量更新包。"
            ));
        }
        None
    }

    pub fn apply_package(
        &self,
        file: &Path,
        expected: Option<&str>,
        mut progress: impl FnMut(String),
    ) -> Result<u64> {
        let _lock = self.lock()?;
        let config = self.config()?;
        if let Some(archive) = UpdateArchive::new(file)? {
            let feed = Feed::Archive(archive);
            let (catalog, fingerprint) = Self::signed_catalog(&feed, &config.public_key)?;
            ensure!(
                expected.is_none_or(|value| value == fingerprint),
                "更新包已变化，请重新选择。"
            );
            let program = catalog.program.context("此 ZIP 只有内容包。")?;
            let workspace = self.workspace()?;
            progress("正在核对已有文件…".to_owned());
            let plan = self.plan(&workspace, &program)?;
            let Feed::Archive(archive) = &feed else {
                unreachable!()
            };
            if let Some(issue) = self.archive_issue(archive, &program, &workspace, &plan) {
                anyhow::bail!("{issue}");
            }
            self.activate(&feed, program, plan, progress)
        } else {
            ensure!(!self.installed(), "当前目录已有游戏，请选择签名更新包。");
            let (mut archive, fingerprint) =
                package::open_base(file, config.base_archive_sha256.as_deref())?;
            ensure!(
                expected.is_none_or(|value| value == fingerprint),
                "更新包已变化，请重新选择。"
            );
            package::install_base(&mut archive, &self.root, progress)?;
            Ok(0)
        }
    }

    fn activate(
        &self,
        feed: &Feed,
        program: Program,
        plan: Plan,
        mut progress: impl FnMut(String),
    ) -> Result<u64> {
        let mut workspace = self.workspace()?;
        ensure!(
            program.revision >= workspace.launcher_revision,
            "该更新源的程序版本较旧。"
        );
        if !plan.differs && workspace.launcher_revision == program.revision {
            return Ok(0);
        }
        let clients = self.root.join("UnityRebuilt");
        let servers = self.root.join("LocalServer");
        for folder in [&clients, &servers] {
            ensure_path(folder)?;
            fs::create_dir_all(folder)?;
        }
        let client = Builder::new()
            .prefix(&format!("WindowsBuild-launcher-{}-", program.revision))
            .tempdir_in(clients)?;
        let server = Builder::new()
            .prefix(&format!("WindowsLauncher-{}-", program.revision))
            .tempdir_in(servers)?;
        let mut downloaded = 0;
        for (i, entry) in program.files.iter().enumerate() {
            if i % 8 == 0 || !plan.reuse.contains_key(&entry.path) {
                progress(format!(
                    "正在准备程序文件  {} / {} · 已下载 {}",
                    i + 1,
                    program.files.len(),
                    size_label(downloaded)
                ));
            }
            let (component, name) = entry.path.split_once('/').unwrap();
            let target = if component == "client" {
                client.path()
            } else {
                server.path()
            }
            .join(relative(name)?);
            fs::create_dir_all(target.parent().unwrap())?;
            downloaded += self
                .materialize(feed, &plan, entry, &target)
                .with_context(|| format!("更新 {} 失败", entry.path))?;
        }
        let active_client = self.workspace_program_path(&workspace.client_path, PLAYER)?;
        let local_layout = active_client.parent().unwrap().join(PORTRAIT_LAYOUT);
        let layout = client.path().join(PORTRAIT_LAYOUT);
        if local_layout.is_file() && !layout.exists() {
            ensure_path(&local_layout)?;
            fs::create_dir_all(layout.parent().unwrap())?;
            fs::copy(local_layout, layout)?;
        }
        // Both components are complete before the single activation write.
        let client_path = client.path().join(PLAYER);
        let server_path = server.path().join(SERVER);
        workspace
            .retired_client_paths
            .retain(|path| path != &workspace.client_path);
        workspace
            .retired_client_paths
            .push(workspace.client_path.clone());
        workspace.client_path = client_path
            .strip_prefix(&self.root)?
            .to_string_lossy()
            .replace('\\', "/");
        workspace.server_path = server_path
            .strip_prefix(&self.root)?
            .to_string_lossy()
            .replace('\\', "/");
        workspace.launcher_revision = program.revision;
        workspace.launcher_title = program.title;
        write_atomic(
            &self.root.join(WORKSPACE),
            &serde_json::to_vec_pretty(&workspace)?,
        )?;
        let _ = client.keep();
        let _ = server.keep();
        Ok(downloaded)
    }

    fn materialize(&self, feed: &Feed, plan: &Plan, entry: &Entry, target: &Path) -> Result<u64> {
        if let Some(source) = plan.reuse.get(&entry.path) {
            let suffix = source
                .extension()
                .and_then(|s| s.to_str())
                .unwrap_or_default();
            let large_assets = entry.object.size >= 16 * 1024 * 1024
                && matches!(suffix, "unity3d" | "resS" | "resource");
            if !large_assets || fs::hard_link(source, target).is_err() {
                fs::copy(source, target)?;
            }
            ensure!(
                matches_file(target, &entry.object)?,
                "本机文件在更新期间发生了变化。"
            );
            return Ok(0);
        }
        let (source, bytes) = self.fetch(feed, &entry.object)?;
        let mut output = File::create(target)?;
        self.unpack(&source, &mut output, &entry.object)?;
        output.sync_all()?;
        Ok(bytes)
    }

    fn mod_command(
        &self,
        workspace: &Workspace,
        arguments: &[&str],
        archive: Option<&Path>,
    ) -> Result<Vec<u8>> {
        let server = self.workspace_program_path(&workspace.server_path, SERVER)?;
        let saves = self.save_root()?;
        let mut command = Command::new(server);
        command
            .args(["--save-root"])
            .arg(saves)
            .arg("--mod-command")
            .args(arguments)
            .current_dir(&self.root);
        if let Some(zip) = archive {
            command.arg("--mod-file").arg(zip);
        }
        hidden(&mut command);
        let result = command.output()?;
        ensure!(
            result.status.success(),
            "战灵助手处理内容包失败。{}",
            String::from_utf8_lossy(&result.stderr).trim()
        );
        Ok(result.stdout)
    }

    fn mods(&self, workspace: &Workspace) -> Result<Vec<InstalledMod>> {
        let list: ModList =
            serde_json::from_slice(&self.mod_command(workspace, &["list"], None)?)?;
        Ok(list.mods)
    }

    pub fn installed_mods(&self) -> Result<Vec<InstalledMod>> {
        self.mods(&self.workspace()?)
    }

    pub fn manage_mod(
        &self,
        operation: &str,
        id: Option<&str>,
        file: Option<&Path>,
    ) -> Result<Vec<InstalledMod>> {
        let _lock = self.lock()?;
        let workspace = self.workspace()?;
        let mut args = vec![operation];
        if let Some(id) = id {
            args.extend(["--mod-id", id]);
        }
        self.mod_command(&workspace, &args, file)?;
        self.mods(&workspace)
    }

    pub fn save_root(&self) -> Result<PathBuf> {
        let path = env::var_os("BNSM_SAVE_ROOT")
            .map(PathBuf::from)
            .or_else(|| {
                env::var_os("LOCALAPPDATA").map(|base| PathBuf::from(base).join("BnsmLocalGame"))
            })
            .context("找不到本游戏的存档目录。")?;
        Ok(std::path::absolute(path)?)
    }

    pub fn server_path(&self) -> Result<PathBuf> {
        self.workspace_program_path(&self.workspace()?.server_path, SERVER)
    }

    pub fn content(&self, id: &str, mut progress: impl FnMut(String)) -> Result<u64> {
        let _lock = self.lock()?;
        let (feed, catalog) = self.source()?;
        let workspace = self.workspace()?;
        let item: Content = catalog
            .contents
            .into_iter()
            .find(|c| c.id == id)
            .context("更新源中找不到这个内容包。")?;
        ensure!(
            workspace.launcher_revision >= item.minimum_revision,
            "请先安装支持这个内容包的程序更新。"
        );
        if self
            .mods(&workspace)?
            .iter()
            .any(|m| m.id == id && m.version >= item.version)
        {
            return Ok(0);
        }
        progress(format!("正在准备「{}」…", item.title));
        let (source, bytes) = self.fetch(&feed, &item.object)?;
        ensure!(
            content_identity(&source)? == (id.to_owned(), item.version),
            "内容包编号或版本与更新清单不符。"
        );
        // The manager validates the ZIP and applies its own save/launch lease.
        self.mod_command(&workspace, &["import"], Some(&source))?;
        ensure!(
            self.mods(&workspace)?
                .iter()
                .any(|mod_| mod_.id == id && mod_.version == item.version),
            "战灵助手没有返回清单中的内容包版本，请检查更新源。"
        );
        Ok(bytes)
    }

    pub fn play(&self, headless: bool) -> Result<Child> {
        let _lock = self.lock()?;
        let mut args = Vec::new();
        if headless {
            args.push(OsStr::new("-HeadlessTest"));
        }
        let connection = crate::management::connection_path(headless, &self.save_root()?)?;
        args.extend([OsStr::new("-ConnectionFile"), connection.as_os_str()]);
        self.script(&self.root.join(LAUNCH_SCRIPT), &args)
    }

    pub fn manager(&self) -> Result<Child> {
        self.script(&self.root.join("SaveManager.ps1"), &[])
    }

    pub(crate) fn script(&self, file: &Path, args: &[&OsStr]) -> Result<Child> {
        ensure!(file.is_file(), "缺少启动文件 {}。", file.display());
        let system_root = env::var_os("SystemRoot").context("找不到 Windows 系统目录。")?;
        let exe = PathBuf::from(system_root).join("System32/WindowsPowerShell/v1.0/powershell.exe");
        let mut command = Command::new(exe);
        command
            .args(["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File"])
            .arg(file)
            .args(args)
            .current_dir(&self.root);
        hidden(&mut command);
        command
            .spawn()
            .with_context(|| format!("无法启动 {}", file.display()))
    }
}

pub fn hidden(command: &mut Command) {
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
}

pub fn size_label(bytes: u64) -> String {
    if bytes >= 1024 * 1024 {
        format!("{:.1} MiB", bytes as f64 / (1024.0 * 1024.0))
    } else if bytes >= 1024 {
        format!("{:.1} KiB", bytes as f64 / 1024.0)
    } else {
        format!("{bytes} B")
    }
}
