use crate::catalog::{CATALOG, Catalog, relative};
use anyhow::{Context, Result, ensure};
use std::{
    cell::RefCell,
    collections::{BTreeMap, BTreeSet},
    fs::{self, File},
    io::{self, Read, Seek, Write},
    path::Path,
};
use tempfile::{Builder, NamedTempFile};
use zip::{ZipArchive, ZipWriter, write::SimpleFileOptions};

const BASE_FOLDER: &str = "BnsmLocal-Windows-x64/";
// SHA-256 of the canonical v1.106.0 launcher-compatible game archive.
const BASE_SHA256: &str = "054a3f19bbf5a443d503f12bd6e409f86d9708af9ef8a3ca8375f55ceae672e7";

pub struct UpdateArchive {
    archive: RefCell<ZipArchive<File>>,
    prefix: &'static str,
}

impl UpdateArchive {
    pub fn new(path: &Path) -> Result<Option<Self>> {
        let archive = ZipArchive::new(open_package(path)?).context("无法打开 ZIP 包。")?;
        let root = archive.file_names().any(|name| name == CATALOG);
        let nested = archive
            .file_names()
            .any(|name| name == "LauncherFeed/catalog.json");
        ensure!(!(root && nested), "ZIP 包包含多个更新清单。");
        let prefix = match (root, nested) {
            (true, false) => "",
            (false, true) => "LauncherFeed/",
            _ => return Ok(None),
        };
        Ok(Some(Self {
            archive: RefCell::new(archive),
            prefix,
        }))
    }

    pub fn has(&self, name: &str) -> bool {
        let name = format!("{}{name}", self.prefix);
        self.archive
            .borrow()
            .file_names()
            .any(|entry| entry == name)
    }

    pub fn read(&self, name: &str, limit: u64, output: &mut dyn Write) -> Result<u64> {
        let mut archive = self.archive.borrow_mut();
        let entry = archive
            .by_name(&format!("{}{name}", self.prefix))
            .with_context(|| format!("包内缺少 {name}，请先安装前置版本或选择完整更新包。"))?;
        ensure!(
            entry.is_file() && entry.size() <= limit,
            "ZIP 包内文件长度无效。"
        );
        let size = io::copy(&mut entry.take(limit + 1), output)?;
        ensure!(size <= limit, "ZIP 包内文件长度无效。");
        Ok(size)
    }
}

pub fn open_base(path: &Path, expected: Option<&str>) -> Result<(ZipArchive<File>, String)> {
    use sha2::{Digest, Sha256};
    let mut file = open_package(path)?;
    let mut hash = Sha256::new();
    io::copy(&mut file, &mut hash)?;
    let hash = hex::encode(hash.finalize());
    ensure!(
        hash.eq_ignore_ascii_case(expected.unwrap_or(BASE_SHA256)),
        "无法验证此包。请选择签名更新包或当前发布的游戏完整包。"
    );
    // Keep the same open handle from verification through extraction.
    file.rewind()?;
    Ok((ZipArchive::new(file)?, hash))
}

fn open_package(path: &Path) -> Result<File> {
    let mut options = File::options();
    options.read(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        // Allow other readers while holding the exact file through validation and extraction.
        options.share_mode(1);
    }
    Ok(options.open(path)?)
}

pub fn install_base(
    archive: &mut ZipArchive<File>,
    destination: &Path,
    mut progress: impl FnMut(String),
) -> Result<()> {
    let parent = destination.parent().context("无法确定游戏安装位置。")?;
    ensure!(
        !destination.exists(),
        "Game 目录已存在，请选择已有游戏目录或空的启动器目录。"
    );
    let stage = Builder::new().prefix(".bnsm-install-").tempdir_in(parent)?;
    let mut paths = BTreeSet::new();
    let total = archive.len();
    for index in 0..total {
        let mut entry = archive.by_index(index)?;
        let name = entry
            .name()
            .strip_prefix(BASE_FOLDER)
            .context("完整包目录结构错误。")?;
        let path = relative(name.trim_end_matches('/'))?;
        ensure!(
            paths.insert(name.trim_end_matches('/').to_lowercase()),
            "完整包包含重名文件。"
        );
        let target = stage.path().join(path);
        if entry.is_dir() {
            fs::create_dir_all(target)?;
        } else {
            if index % 40 == 0 {
                progress(format!("正在安装游戏 · {} / {total}", index + 1));
            }
            fs::create_dir_all(target.parent().unwrap())?;
            let mut file = File::options().write(true).create_new(true).open(target)?;
            io::copy(&mut entry, &mut file)?;
            file.sync_all()?;
        }
    }
    for required in [
        "Start-RecoveryGame.ps1",
        "LocalWorkspace.json",
        "UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe",
        "LocalServer/data/packet-keys.json",
        "LocalServer/WindowsLatest/Bnsm.LocalServer.exe",
    ] {
        ensure!(
            stage.path().join(required).is_file(),
            "完整包缺少 {required}。"
        );
    }
    fs::rename(stage.path(), destination)?;
    Ok(())
}

pub fn bundle(feed: &Path, output: &Path, key: &str, baseline: Option<&Path>) -> Result<()> {
    let catalog_path = feed.join(CATALOG);
    let bytes = fs::read(&catalog_path)?;
    let catalog: Catalog = crate::catalog::parse_signed(&bytes, key)?;
    let program = catalog.program.context("更新包需要包含程序清单。")?;
    let previous = if let Some(path) = baseline {
        let prior = crate::catalog::parse_signed(&fs::read(path)?, key)?
            .program
            .context("基准文件缺少程序清单。")?;
        ensure!(
            program.revision > prior.revision,
            "增量包的目标版本必须高于基准版本。"
        );
        prior
            .files
            .into_iter()
            .map(|entry| (entry.path, entry.object))
            .collect::<BTreeMap<_, _>>()
    } else {
        BTreeMap::new()
    };
    let mut objects = BTreeSet::new();
    for entry in program.files {
        if previous
            .get(&entry.path)
            .is_some_and(|old| old.sha256 == entry.object.sha256 && old.size == entry.object.size)
        {
            continue;
        }
        objects.insert((entry.object.name(), entry.object.transfer_size));
    }
    if baseline.is_none() {
        for item in catalog.contents {
            objects.insert((item.object.name(), item.object.transfer_size));
        }
    }
    let output_dir = output
        .parent()
        .filter(|path| !path.as_os_str().is_empty())
        .unwrap_or(Path::new("."));
    let mut temp = NamedTempFile::new_in(output_dir)?;
    let mut zip = ZipWriter::new(temp.as_file_mut());
    let options = SimpleFileOptions::default().compression_method(zip::CompressionMethod::Stored);
    zip.start_file(CATALOG, options)?;
    zip.write_all(&bytes)?;
    for (name, size) in objects {
        let mut input = File::open(feed.join("objects").join(&name))?;
        ensure!(
            input.metadata()?.len() == size,
            "更新源中 {name} 的长度与清单不符。"
        );
        zip.start_file(
            format!("objects/{name}"),
            options.large_file(size >= u32::MAX as u64),
        )?;
        io::copy(&mut input, &mut zip)?;
    }
    zip.finish()?;
    temp.as_file().sync_all()?;
    temp.persist(output).map_err(|error| error.error)?;
    Ok(())
}
