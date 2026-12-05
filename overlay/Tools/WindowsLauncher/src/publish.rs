use crate::catalog::{
    CATALOG, Catalog, Content, Entry, Envelope, Object, Program, content_identity, hash_file,
    is_reparse, relative,
};
use crate::launcher::write_atomic;
use anyhow::{Context, Result, ensure};
use base64::{Engine, engine::general_purpose::STANDARD};
use ed25519_dalek::{Signer, SigningKey};
use flate2::{Compression, write::GzEncoder};
use serde::Deserialize;
use std::{
    fs::{self, File, OpenOptions},
    io::{self, Write},
    path::Path,
};
use tempfile::NamedTempFile;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Plan {
    program: Option<Build>,
    contents: Vec<Pack>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Build {
    revision: u64,
    title: String,
    client: String,
    server: String,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Pack {
    title: String,
    file: String,
    minimum_revision: u64,
}

pub fn keygen(path: &Path) -> Result<String> {
    let mut seed = [0; 32];
    getrandom::fill(&mut seed).map_err(|error| anyhow::anyhow!("无法生成发布密钥：{error}"))?;
    let key = SigningKey::from_bytes(&seed);
    let mut file = OpenOptions::new().write(true).create_new(true).open(path)?;
    file.write_all(hex::encode(seed).as_bytes())?;
    file.sync_all()?;
    Ok(hex::encode(key.verifying_key().to_bytes()))
}

pub fn publish(plan: &Path, source: &Path, feed: &Path, key_path: &Path) -> Result<String> {
    let plan: Plan = serde_json::from_slice(&fs::read(plan)?)?;
    let mut seed = [0; 32];
    hex::decode_to_slice(fs::read_to_string(key_path)?.trim(), &mut seed)
        .context("发布密钥格式无效。")?;
    let key = SigningKey::from_bytes(&seed);
    let objects = feed.join("objects");
    fs::create_dir_all(&objects)?;
    let mut catalog = Catalog {
        schema: 1,
        program: None,
        contents: Vec::new(),
    };
    if let Some(build) = plan.program {
        let mut files = Vec::new();
        scan(
            &source.join(relative(&build.client)?),
            "client",
            &objects,
            &mut files,
        )?;
        scan(
            &source.join(relative(&build.server)?),
            "server",
            &objects,
            &mut files,
        )?;
        files.sort_by(|a, b| a.path.cmp(&b.path));
        catalog.program = Some(Program {
            revision: build.revision,
            title: build.title,
            files,
        });
    }
    for pack in plan.contents {
        let path = source.join(relative(&pack.file)?);
        let (id, version) = content_identity(&path)?;
        catalog.contents.push(Content {
            id,
            title: pack.title,
            version,
            minimum_revision: pack.minimum_revision,
            object: pack_file(&path, &objects, false)?,
        });
    }
    catalog.validate()?;
    let manifest = serde_json::to_vec(&catalog)?;
    let envelope = Envelope {
        signature: hex::encode(key.sign(&manifest).to_bytes()),
        manifest: STANDARD.encode(manifest),
    };
    write_atomic(&feed.join(CATALOG), &serde_json::to_vec(&envelope)?)?;
    Ok(hex::encode(key.verifying_key().to_bytes()))
}

fn scan(path: &Path, prefix: &str, objects: &Path, files: &mut Vec<Entry>) -> Result<()> {
    for child in fs::read_dir(path)? {
        let child = child?;
        let meta = fs::symlink_metadata(child.path())?;
        ensure!(
            !is_reparse(&meta),
            "发布目录不能包含链接：{}",
            child.path().display()
        );
        let name = child
            .file_name()
            .into_string()
            .map_err(|_| anyhow::anyhow!("发布文件名称无法编码。"))?;
        let location = format!("{prefix}/{name}");
        relative(&location)?;
        if meta.is_dir() {
            scan(&child.path(), &location, objects, files)?;
        } else if meta.is_file() && !name.ends_with(".pdb") && name != "build-result.json" {
            files.push(Entry {
                path: location,
                object: pack_file(&child.path(), objects, true)?,
            });
        }
    }
    Ok(())
}

fn pack_file(path: &Path, objects: &Path, gzip: bool) -> Result<Object> {
    let size = fs::metadata(path)?.len();
    let mut object = Object {
        sha256: hash_file(path)?,
        size,
        transfer_size: size,
        gzip,
    };
    let target = objects.join(object.name());
    if !target.is_file() {
        let mut file = NamedTempFile::new_in(objects)?;
        let mut input = File::open(path)?;
        if gzip {
            let mut encoder = GzEncoder::new(file.as_file_mut(), Compression::fast());
            io::copy(&mut input, &mut encoder)?;
            encoder.finish()?;
        } else {
            io::copy(&mut input, &mut file)?;
        }
        file.as_file().sync_all()?;
        file.persist(&target).map_err(|e| e.error)?;
    }
    object.transfer_size = fs::metadata(target)?.len();
    Ok(object)
}
