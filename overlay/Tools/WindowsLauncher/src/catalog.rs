use anyhow::{Context, Result, bail, ensure};
use base64::{Engine, engine::general_purpose::STANDARD};
use ed25519_dalek::{Signature, VerifyingKey};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::{
    collections::BTreeSet,
    fs,
    io::{self, Read},
    path::{Path, PathBuf},
};

pub const CATALOG: &str = "catalog.json";
pub const MAX_CATALOG: u64 = 4 * 1024 * 1024;

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Config {
    pub feed: String,
    pub public_key: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub base_archive_sha256: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Envelope {
    pub manifest: String,
    pub signature: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Catalog {
    pub schema: u32,
    pub program: Option<Program>,
    pub contents: Vec<Content>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Program {
    pub revision: u64,
    pub title: String,
    pub files: Vec<Entry>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Content {
    pub id: String,
    pub title: String,
    pub version: u32,
    pub minimum_revision: u64,
    pub object: Object,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Entry {
    pub path: String,
    pub object: Object,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Object {
    pub sha256: String,
    pub size: u64,
    pub transfer_size: u64,
    pub gzip: bool,
}

impl Object {
    pub fn name(&self) -> String {
        format!("{}.{}", self.sha256, if self.gzip { "gz" } else { "raw" })
    }

    fn validate(&self) -> Result<()> {
        ensure!(
            self.sha256.len() == 64
                && self
                    .sha256
                    .bytes()
                    .all(|c| c.is_ascii_digit() || (b'a'..=b'f').contains(&c)),
            "更新对象的哈希无效。"
        );
        ensure!(
            self.size < u64::MAX && self.transfer_size < u64::MAX,
            "更新对象的长度无效。"
        );
        ensure!(
            self.gzip && self.transfer_size > 0 || !self.gzip && self.size == self.transfer_size,
            "更新对象的下载长度无效。"
        );
        Ok(())
    }
}

pub fn hash_file(path: &Path) -> Result<String> {
    let mut file = fs::File::open(path).with_context(|| format!("无法读取 {}", path.display()))?;
    let mut hash = Sha256::new();
    io::copy(&mut file, &mut hash)?;
    Ok(hex::encode(hash.finalize()))
}

pub fn content_identity(path: &Path) -> Result<(String, u32)> {
    #[derive(Deserialize)]
    #[serde(rename_all = "PascalCase")]
    struct Manifest {
        id: String,
        version: u32,
    }
    let mut zip = zip::ZipArchive::new(fs::File::open(path)?)?;
    let entry = zip
        .by_name("manifest.json")
        .context("内容包缺少 manifest.json。")?;
    ensure!(entry.size() <= 64 * 1024, "内容包清单过大。");
    let mut bytes = Vec::new();
    entry.take(64 * 1024 + 1).read_to_end(&mut bytes)?;
    ensure!(bytes.len() <= 64 * 1024, "内容包清单过大。");
    let manifest: Manifest =
        serde_json::from_slice(bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes))?;
    Ok((manifest.id, manifest.version))
}

pub fn parse_signed(bytes: &[u8], public_key: &str) -> Result<Catalog> {
    let envelope: Envelope = serde_json::from_slice(bytes).context("更新清单格式无效。")?;
    let manifest = STANDARD
        .decode(envelope.manifest)
        .context("更新清单编码无效。")?;
    let mut key = [0; 32];
    hex::decode_to_slice(public_key, &mut key).context("启动器的公钥配置无效。")?;
    let key = VerifyingKey::from_bytes(&key)?;
    let signature = Signature::from_slice(&hex::decode(envelope.signature)?)?;
    key.verify_strict(&manifest, &signature)
        .context("更新清单签名无效。")?;
    let catalog: Catalog = serde_json::from_slice(&manifest)?;
    catalog.validate()?;
    Ok(catalog)
}

pub fn relative(name: &str) -> Result<PathBuf> {
    ensure!(!name.is_empty() && name.len() <= 350, "文件路径无效。");
    let mut path = PathBuf::new();
    for part in name.split('/') {
        let upper = part.split('.').next().unwrap_or("").to_ascii_uppercase();
        let reserved = matches!(
            upper.as_str(),
            "CON" | "AUX" | "NUL" | "PRN" | "CONIN$" | "CONOUT$"
        ) || (upper.starts_with("COM") || upper.starts_with("LPT"))
            && matches!(
                &upper[3..],
                "0" | "1" | "2" | "3" | "4" | "5" | "6" | "7" | "8" | "9" | "¹" | "²" | "³"
            );
        ensure!(
            !reserved
                && !part.is_empty()
                && !part.ends_with(['.', ' '])
                && !part
                    .chars()
                    .any(|c| c.is_control() || "\\:*?\"<>|".contains(c)),
            "文件路径无效：{name}"
        );
        path.push(part);
    }
    Ok(path)
}

pub fn is_reparse(meta: &fs::Metadata) -> bool {
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        meta.file_attributes() & 0x400 != 0
    }
    #[cfg(not(windows))]
    {
        meta.file_type().is_symlink()
    }
}

impl Catalog {
    pub fn validate(&self) -> Result<()> {
        ensure!(self.schema == 1, "当前启动器无法读取这个更新清单版本。");
        if let Some(program) = &self.program {
            ensure!(
                program.revision > 0 && !program.title.trim().is_empty(),
                "程序版本无效。"
            );
            let mut paths = BTreeSet::new();
            for file in &program.files {
                relative(&file.path)?;
                let Some((component, _)) = file.path.split_once('/') else {
                    bail!("程序文件必须属于客户端或服务端。")
                };
                ensure!(
                    matches!(component, "client" | "server"),
                    "更新清单包含未知目录。"
                );
                ensure!(
                    paths.insert(file.path.to_lowercase()),
                    "更新清单包含重名程序文件。"
                );
                file.object.validate()?;
            }
            for required in [
                "client/bnsmlocal.exe",
                "client/bnsmlocal_data/managed/assembly-csharp.dll",
                "server/bnsm.localserver.exe",
                "server/bnsm.localserver.dll",
                "server/bnsm.localserver.runtimeconfig.json",
                "server/bnsm.servercore.dll",
                "server/hostfxr.dll",
                "server/hostpolicy.dll",
                "server/coreclr.dll",
            ] {
                ensure!(paths.contains(required), "程序清单缺少 {required}。");
            }
        }
        let mut ids = BTreeSet::new();
        for item in &self.contents {
            ensure!(
                item.id.len() <= 80
                    && item.id.contains('.')
                    && item.id.split('.').all(|p| !p.is_empty()
                        && p.bytes()
                            .all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || c == b'-')),
                "内容包编号无效。"
            );
            ensure!(
                ids.insert(&item.id) && item.version > 0 && !item.title.trim().is_empty(),
                "内容包版本、标题或编号无效。"
            );
            ensure!(!item.object.gzip, "内容包应使用 ZIP 原文件。");
            item.object.validate()?;
        }
        Ok(())
    }
}
