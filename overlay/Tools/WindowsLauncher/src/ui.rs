use crate::{
    launcher::{InstalledMod, Launcher, PackageStatus, Status, size_label},
    management::{Bot, STRENGTHS, STYLES},
};
use anyhow::{Result, ensure};
use std::{
    ffi::{OsStr, OsString},
    mem::{size_of, zeroed},
    os::windows::ffi::OsStringExt,
    path::{Path, PathBuf},
    process::Child,
    ptr::{null, null_mut},
    sync::mpsc::{self, Receiver},
    thread,
};
use windows_sys::Win32::{
    Foundation::{HWND, LPARAM, LRESULT, POINT, RECT, WPARAM},
    Graphics::{Dwm::DwmSetWindowAttribute, Gdi::*},
    System::LibraryLoader::GetModuleHandleW,
    UI::{
        Controls::Dialogs::*,
        HiDpi::*,
        Shell::{DragAcceptFiles, DragFinish, DragQueryFileW, HDROP, ShellExecuteW},
        WindowsAndMessaging::*,
    },
};

const WIDTH: i32 = 1000;
const HEIGHT: i32 = 634;
const BG: u32 = rgb(13, 17, 27);
const SIDEBAR: u32 = rgb(17, 22, 35);
const CARD: u32 = rgb(23, 30, 46);
const BORDER: u32 = rgb(48, 57, 80);
const TEXT: u32 = rgb(243, 246, 255);
const MUTED: u32 = rgb(164, 177, 204);
const ACCENT: u32 = rgb(166, 183, 255);
const GREEN: u32 = rgb(126, 223, 187);
const ERROR: u32 = rgb(255, 168, 159);
const PAGE_SIZE: usize = 4;

const fn rgb(r: u32, g: u32, b: u32) -> u32 {
    r | g << 8 | b << 16
}
fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}
fn bounds(x: i32, y: i32, width: i32, height: i32) -> RECT {
    RECT {
        left: x,
        top: y,
        right: x + width,
        bottom: y + height,
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Page {
    Home,
    Updates,
    Mods,
    Bots,
    Tools,
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum ModsView {
    Installed,
    Catalog,
}

#[derive(Clone, PartialEq, Eq)]
enum Action {
    Page(Page),
    Play,
    Check,
    Update,
    Browse,
    Apply,
    CancelPackage,
    ModsView(ModsView),
    ImportMod,
    ToggleMod(String, bool),
    RemoveMod(String),
    Content(String),
    RefreshBots,
    SelectBot(u32),
    BotStrength,
    BotStyle,
    Generate,
    Configure,
    Savings,
    Settings,
    OpenLogs,
    ExportLogs,
    Previous,
    Next,
    Details,
}

enum Effect {
    Browse,
    Mod,
    Export,
    Remove(String),
    Open(PathBuf),
    Error(String),
}

enum Work {
    Check,
    Update,
    Inspect(PathBuf),
    Apply(PathBuf, String),
    ListMods,
    ImportMod(PathBuf),
    ChangeMod(String, &'static str),
    Content(String),
    ListBots,
    Generate(&'static str),
    Configure(u32, &'static str, &'static str),
    Export(PathBuf),
}

enum Reply {
    Check(Status),
    Program(String),
    Inspect(PathBuf, PackageStatus),
    Mods(Vec<InstalledMod>, Option<String>),
    Bots(Vec<Bot>, Option<String>),
    Info(String),
}

enum Notice {
    Progress(String),
    Done(Result<Reply, String>),
}

struct App {
    launcher: Launcher,
    installed: bool,
    title: String,
    connection: String,
    local: bool,
    status: Option<Status>,
    package: Option<(PathBuf, PackageStatus)>,
    mods: Vec<InstalledMod>,
    mods_view: ModsView,
    bots: Option<Vec<Bot>>,
    bot_uid: Option<u32>,
    strength: usize,
    style: usize,
    message: String,
    error: bool,
    page: Page,
    offset: usize,
    pending: Option<Receiver<Notice>>,
    game: Option<Child>,
    settings: Option<Child>,
    buttons: Vec<(RECT, Action)>,
    focus: Option<Action>,
    pressed: Option<Action>,
    dpi: i32,
}

impl App {
    fn sync_connection(&mut self) {
        match self.launcher.connection() {
            Ok(connection) => {
                self.local = connection.use_local;
                self.connection = if connection.use_local {
                    "本地服务端".to_owned()
                } else {
                    format!("{}:{}", connection.host, connection.directory_port)
                };
            }
            Err(_) => {
                self.local = false;
                self.connection = "服务器设置待修复".to_owned();
            }
        }
    }

    fn action(&mut self, action: Action) -> Option<Effect> {
        match action {
            Action::Page(page) => {
                self.page = page;
                self.offset = 0;
                if self.pending.is_none() && self.installed {
                    if page == Page::Mods && self.mods_view == ModsView::Installed {
                        self.work(Work::ListMods);
                    }
                    if page == Page::Bots && self.local {
                        self.work(Work::ListBots);
                    }
                }
            }
            Action::Previous => self.offset = self.offset.saturating_sub(PAGE_SIZE),
            Action::Next => self.offset += PAGE_SIZE,
            Action::Details => return Some(Effect::Error(self.message.clone())),
            Action::Play => match self.launcher.play(false) {
                Ok(child) => {
                    self.game = Some(child);
                    self.message = "游戏启动中…".to_owned();
                    self.error = false;
                }
                Err(error) => self.fail(error),
            },
            Action::Settings => match self.launcher.settings() {
                Ok(child) => self.settings = Some(child),
                Err(error) => self.fail(error),
            },
            Action::Check => {
                self.package = None;
                self.work(Work::Check);
            }
            Action::Update => self.work(Work::Update),
            Action::Browse => return Some(Effect::Browse),
            Action::Apply => {
                if let Some((path, package)) = &self.package {
                    self.work(Work::Apply(path.clone(), package.fingerprint.clone()));
                }
            }
            Action::CancelPackage => self.package = None,
            Action::ModsView(view) => {
                self.mods_view = view;
                self.offset = 0;
                match view {
                    ModsView::Installed => self.work(Work::ListMods),
                    ModsView::Catalog if self.status.is_none() => self.work(Work::Check),
                    ModsView::Catalog => {}
                }
            }
            Action::ImportMod => return Some(Effect::Mod),
            Action::ToggleMod(id, enable) => self.work(Work::ChangeMod(
                id,
                if enable { "enable" } else { "disable" },
            )),
            Action::RemoveMod(id) => return Some(Effect::Remove(id)),
            Action::Content(id) => self.work(Work::Content(id)),
            Action::Savings => {
                if let Err(error) = self.launcher.manager() {
                    self.fail(error);
                }
            }
            Action::OpenLogs => match self.launcher.logs_folder() {
                Ok(path) => return Some(Effect::Open(path)),
                Err(error) => self.fail(error),
            },
            Action::ExportLogs => return Some(Effect::Export),
            Action::RefreshBots => self.work(Work::ListBots),
            Action::SelectBot(uid) => {
                if let Some(bot) = self.bots.iter().flatten().find(|bot| bot.uid == uid) {
                    self.bot_uid = Some(uid);
                    self.strength = STRENGTHS
                        .iter()
                        .position(|(key, _)| *key == bot.strength)
                        .unwrap_or(0);
                    self.style = STYLES
                        .iter()
                        .position(|(key, _)| *key == bot.style)
                        .unwrap_or(0);
                }
            }
            Action::BotStrength => self.strength = (self.strength + 1) % STRENGTHS.len(),
            Action::BotStyle => self.style = (self.style + 1) % STYLES.len(),
            Action::Generate => self.work(Work::Generate(STRENGTHS[self.strength].0)),
            Action::Configure => {
                if let Some(uid) = self.bot_uid {
                    self.work(Work::Configure(
                        uid,
                        STRENGTHS[self.strength].0,
                        STYLES[self.style].0,
                    ));
                }
            }
        }
        None
    }

    fn preview(&mut self, file: PathBuf) {
        if self.pending.is_some() || self.game.is_some() {
            self.fail("请先结束当前任务或退出游戏。");
            return;
        }
        self.package = None;
        self.page = Page::Updates;
        self.work(Work::Inspect(file));
    }

    fn fail(&mut self, error: impl std::fmt::Display) {
        self.error = true;
        self.message = error.to_string();
    }

    fn work(&mut self, work: Work) {
        if self.pending.is_some() {
            return;
        }
        let (send, receive) = mpsc::channel();
        self.error = false;
        self.message = match work {
            Work::Check | Work::Inspect(_) => "正在检查…",
            Work::ListMods | Work::ListBots => "正在读取…",
            _ => "正在处理…",
        }
        .to_owned();
        self.pending = Some(receive);
        let launcher = self.launcher.clone();
        thread::spawn(move || {
            let progress = |text| {
                let _ = send.send(Notice::Progress(text));
            };
            let result = match work {
                Work::Check => launcher.check().map(Reply::Check),
                Work::Update => launcher
                    .update(progress)
                    .map(|bytes| Reply::Program(format!("更新完成 · {}。", size_label(bytes)))),
                Work::Inspect(path) => launcher
                    .inspect_package(&path)
                    .map(|info| Reply::Inspect(path, info)),
                Work::Apply(path, key) => launcher
                    .apply_package(&path, Some(&key), progress)
                    .map(|_| Reply::Program("安装完成。".to_owned())),
                Work::ListMods => launcher
                    .installed_mods()
                    .map(|mods| Reply::Mods(mods, None)),
                Work::ImportMod(path) => launcher
                    .manage_mod("import", None, Some(&path))
                    .map(|mods| Reply::Mods(mods, Some("模组已导入。".to_owned()))),
                Work::ChangeMod(id, operation) => {
                    launcher.manage_mod(operation, Some(&id), None).map(|mods| {
                        Reply::Mods(mods, Some("模组设置已保存，下次启动生效。".to_owned()))
                    })
                }
                Work::Content(id) => launcher
                    .content(&id, progress)
                    .and_then(|_| launcher.check())
                    .map(Reply::Check),
                Work::ListBots => launcher.bots().map(|bots| Reply::Bots(bots, None)),
                Work::Generate(strength) => launcher
                    .generate_bots(4, strength)
                    .map(|bots| Reply::Bots(bots, Some("已添加 4 个人机。".to_owned()))),
                Work::Configure(uid, strength, style) => launcher
                    .configure_bot(uid, strength, style)
                    .map(|bots| Reply::Bots(bots, Some("配置已保存。".to_owned()))),
                Work::Export(path) => launcher
                    .export_logs(&path)
                    .map(|count| Reply::Info(format!("已导出 {count} 个日志文件。"))),
            };
            let _ = send.send(Notice::Done(result.map_err(|e| format!("{e:#}"))));
        });
    }

    fn refresh(&mut self) -> bool {
        let mut changed = false;
        loop {
            match self.pending.as_ref().map(Receiver::try_recv) {
                Some(Ok(Notice::Progress(text))) => {
                    self.message = text;
                    changed = true;
                }
                Some(Ok(Notice::Done(result))) => {
                    self.pending = None;
                    changed = true;
                    self.message.clear();
                    match result {
                        Ok(Reply::Check(status)) => {
                            self.title = status.installed.clone();
                            self.message = status.content_error.clone().unwrap_or_default();
                            self.status = Some(status);
                        }
                        Ok(Reply::Inspect(path, status)) => self.package = Some((path, status)),
                        Ok(Reply::Program(message)) => {
                            self.installed = self.launcher.installed();
                            self.title = self.launcher.titles().unwrap_or_default();
                            self.status = None;
                            self.package = None;
                            self.message = message;
                        }
                        Ok(Reply::Mods(mods, message)) => {
                            self.offset = self
                                .offset
                                .min(mods.len().saturating_sub(1) / PAGE_SIZE * PAGE_SIZE);
                            self.mods = mods;
                            self.message = message.unwrap_or_default();
                        }
                        Ok(Reply::Bots(bots, message)) => {
                            self.offset = self
                                .offset
                                .min(bots.len().saturating_sub(1) / PAGE_SIZE * PAGE_SIZE);
                            self.bots = Some(bots);
                            self.message = message.unwrap_or_default();
                        }
                        Ok(Reply::Info(message)) => self.message = message,
                        Err(error) => self.fail(error),
                    }
                    break;
                }
                Some(Err(mpsc::TryRecvError::Disconnected)) => {
                    self.pending = None;
                    self.fail("操作中断，请重试。");
                    changed = true;
                    break;
                }
                _ => break,
            }
        }
        if let Some(game) = &mut self.game
            && let Ok(Some(status)) = game.try_wait()
        {
            self.game = None;
            self.bots = None;
            self.bot_uid = None;
            if !status.success() {
                self.fail("游戏退出异常，请在「存档与日志」查看。");
            } else if self.pending.is_none() {
                self.message.clear();
            }
            changed = true;
        }
        if let Some(settings) = &mut self.settings
            && let Ok(Some(status)) = settings.try_wait()
        {
            self.settings = None;
            self.sync_connection();
            self.bots = None;
            self.bot_uid = None;
            if !status.success() {
                self.fail("服务器设置窗口异常退出。");
            }
            changed = true;
        }
        changed
    }
}

#[derive(Clone, Copy)]
enum Button {
    Quiet,
    Primary,
    Selected,
}

struct Screen {
    dc: HDC,
    dpi: i32,
}

impl Screen {
    fn px(&self, n: i32) -> i32 {
        n * self.dpi / 96
    }
    fn scale(&self, b: RECT) -> RECT {
        RECT {
            left: self.px(b.left),
            top: self.px(b.top),
            right: self.px(b.right),
            bottom: self.px(b.bottom),
        }
    }

    fn block(&self, b: RECT, color: u32) {
        unsafe {
            let brush = CreateSolidBrush(color);
            FillRect(self.dc, &self.scale(b), brush);
            DeleteObject(brush);
        }
    }

    fn card(&self, b: RECT, color: u32, stroke: u32, round: i32) {
        let b = self.scale(b);
        unsafe {
            let pen = CreatePen(PS_SOLID, 1, stroke);
            let brush = CreateSolidBrush(color);
            let old_p = SelectObject(self.dc, pen);
            let old_b = SelectObject(self.dc, brush);
            RoundRect(
                self.dc,
                b.left,
                b.top,
                b.right,
                b.bottom,
                self.px(round),
                self.px(round),
            );
            SelectObject(self.dc, old_p);
            SelectObject(self.dc, old_b);
            DeleteObject(pen);
            DeleteObject(brush);
        }
    }

    fn text(&self, text: &str, b: RECT, size: i32, ink: u32, bold: bool, center: bool) {
        let mut b = self.scale(b);
        let text = wide(text);
        unsafe {
            let font = CreateFontW(
                -self.px(size),
                0,
                0,
                0,
                if bold { 700 } else { 400 },
                0,
                0,
                0,
                DEFAULT_CHARSET as u32,
                OUT_DEFAULT_PRECIS as u32,
                CLIP_DEFAULT_PRECIS as u32,
                CLEARTYPE_QUALITY as u32,
                0,
                wide("Microsoft YaHei UI").as_ptr(),
            );
            let old = SelectObject(self.dc, font);
            SetBkMode(self.dc, TRANSPARENT as i32);
            SetTextColor(self.dc, ink);
            DrawTextW(
                self.dc,
                text.as_ptr(),
                (text.len() - 1) as i32,
                &mut b,
                DT_SINGLELINE
                    | DT_VCENTER
                    | DT_NOPREFIX
                    | DT_END_ELLIPSIS
                    | if center { DT_CENTER } else { DT_LEFT },
            );
            SelectObject(self.dc, old);
            DeleteObject(font);
        }
    }

    fn button(
        &self,
        app: &mut App,
        b: RECT,
        label: &str,
        action: Action,
        enabled: bool,
        style: Button,
    ) {
        let (fill, ink) = if !enabled {
            (CARD, rgb(111, 125, 154))
        } else {
            match style {
                Button::Quiet => (rgb(31, 40, 60), TEXT),
                Button::Primary => (ACCENT, rgb(19, 25, 46)),
                Button::Selected => (rgb(44, 54, 91), ACCENT),
            }
        };
        let stroke = if app.focus.as_ref() == Some(&action) {
            ACCENT
        } else {
            fill
        };
        self.card(b, fill, stroke, 12);
        self.text(label, b, 14, ink, true, true);
        if enabled {
            app.buttons.push((self.scale(b), action));
        }
    }

    fn title(&self, label: &str) {
        self.text(label, bounds(246, 33, 704, 42), 30, TEXT, true, false);
    }

    fn paint(&self, app: &mut App) {
        self.block(bounds(0, 0, WIDTH, HEIGHT), BG);
        self.block(bounds(0, 0, 210, HEIGHT), SIDEBAR);
        self.block(bounds(209, 0, 1, HEIGHT), BORDER);
        self.card(bounds(23, 27, 42, 42), ACCENT, ACCENT, 15);
        self.text(
            "剑",
            bounds(23, 27, 42, 42),
            23,
            rgb(19, 25, 46),
            true,
            true,
        );
        self.text("战斗吧剑灵", bounds(77, 27, 108, 27), 18, TEXT, true, false);
        self.text("Windows", bounds(77, 54, 106, 16), 11, MUTED, false, false);
        app.buttons.clear();
        for (i, (page, label)) in [
            (Page::Home, "首页"),
            (Page::Updates, "程序更新"),
            (Page::Mods, "模组"),
            (Page::Bots, "人机配置"),
            (Page::Tools, "存档与日志"),
        ]
        .into_iter()
        .enumerate()
        {
            let y = 112 + i as i32 * 55;
            let active = app.page == page;
            let area = bounds(22, y, 165, 43);
            if active || app.focus.as_ref() == Some(&Action::Page(page)) {
                self.card(
                    area,
                    rgb(40, 49, 77),
                    if active { rgb(40, 49, 77) } else { ACCENT },
                    12,
                );
            }
            if active {
                self.block(bounds(23, y + 10, 3, 23), ACCENT);
            }
            self.text(
                label,
                bounds(41, y, 140, 43),
                15,
                if active { TEXT } else { MUTED },
                active,
                false,
            );
            app.buttons.push((self.scale(area), Action::Page(page)));
        }
        self.block(bounds(24, 522, 161, 1), BORDER);
        self.text("服务器", bounds(24, 537, 140, 20), 12, MUTED, false, false);
        self.text(
            &app.connection,
            bounds(24, 561, 161, 23),
            14,
            TEXT,
            true,
            false,
        );
        self.button(
            app,
            bounds(24, 591, 161, 29),
            "服务器设置",
            Action::Settings,
            app.installed && app.settings.is_none() && app.game.is_none(),
            Button::Quiet,
        );
        match app.page {
            Page::Home => self.home(app),
            Page::Updates => self.updates(app),
            Page::Mods => self.mods(app),
            Page::Bots => self.bots(app),
            Page::Tools => self.tools(app),
        }
        self.block(bounds(246, 585, 720, 1), BORDER);
        self.text(
            &app.message,
            bounds(248, 595, if app.error { 612 } else { 715 }, 27),
            14,
            if app.error { ERROR } else { MUTED },
            false,
            false,
        );
        if app.error {
            self.button(
                app,
                bounds(870, 595, 96, 28),
                "详情",
                Action::Details,
                true,
                Button::Quiet,
            );
        }
    }

    fn home(&self, app: &mut App) {
        self.title("首页");
        self.card(bounds(246, 101, 720, 276), CARD, BORDER, 23);
        self.block(bounds(271, 126, 41, 3), ACCENT);
        self.text(
            "战斗吧剑灵",
            bounds(271, 157, 522, 57),
            41,
            TEXT,
            true,
            false,
        );
        self.text(
            &app.title,
            bounds(274, 227, 526, 24),
            15,
            MUTED,
            false,
            false,
        );
        let playing = app.game.is_some();
        if app.installed {
            self.button(
                app,
                bounds(273, 296, 203, 51),
                if playing {
                    "游戏运行中"
                } else {
                    "启动游戏"
                },
                Action::Play,
                !playing && app.pending.is_none() && app.settings.is_none(),
                Button::Primary,
            );
        } else {
            self.button(
                app,
                bounds(273, 296, 203, 51),
                "选择游戏完整包",
                Action::Browse,
                app.pending.is_none(),
                Button::Primary,
            );
        }
        self.card(bounds(246, 402, 350, 128), CARD, BORDER, 17);
        self.text("程序更新", bounds(267, 420, 309, 30), 19, TEXT, true, false);
        let update = app.status.as_ref().and_then(|s| {
            s.program_update
                .then(|| format!("可更新 · {}", size_label(s.program_bytes)))
        });
        self.text(
            update.as_deref().unwrap_or("支持拖入更新包"),
            bounds(267, 459, 308, 24),
            14,
            MUTED,
            false,
            false,
        );
        self.button(
            app,
            bounds(466, 488, 110, 29),
            "打开",
            Action::Page(Page::Updates),
            true,
            Button::Quiet,
        );
        self.card(bounds(616, 402, 350, 128), CARD, BORDER, 17);
        self.text("服务器", bounds(636, 420, 308, 30), 19, TEXT, true, false);
        self.text(
            &app.connection,
            bounds(636, 459, 308, 24),
            14,
            MUTED,
            false,
            false,
        );
        self.button(
            app,
            bounds(836, 488, 110, 29),
            "设置",
            Action::Settings,
            app.installed && app.settings.is_none() && app.game.is_none(),
            Button::Quiet,
        );
    }

    fn updates(&self, app: &mut App) {
        self.title("程序更新");
        let idle = app.pending.is_none() && app.game.is_none();
        self.button(
            app,
            bounds(835, 36, 131, 33),
            "检查更新",
            Action::Check,
            idle && app.installed,
            Button::Quiet,
        );
        self.card(bounds(246, 101, 720, 183), CARD, BORDER, 19);
        self.text(
            "拖入完整包或差量补丁",
            bounds(269, 125, 673, 43),
            25,
            TEXT,
            true,
            false,
        );
        self.text("ZIP", bounds(270, 176, 658, 26), 13, MUTED, false, false);
        self.button(
            app,
            bounds(269, 220, 153, 40),
            "选择更新包",
            Action::Browse,
            idle,
            Button::Primary,
        );
        self.card(bounds(246, 308, 720, 222), CARD, BORDER, 18);
        if let Some((path, status)) = &app.package {
            let status = status.clone();
            let filename = path
                .file_name()
                .unwrap_or_default()
                .to_string_lossy()
                .into_owned();
            self.text(
                &format!("{} · {}", status.kind, filename),
                bounds(270, 328, 670, 24),
                14,
                MUTED,
                false,
                false,
            );
            self.text(
                &status.title,
                bounds(270, 364, 670, 38),
                23,
                TEXT,
                true,
                false,
            );
            if let Some(issue) = &status.issue {
                self.text(issue, bounds(270, 411, 670, 26), 15, ERROR, false, false);
            } else {
                let info = if status.kind == "完整安装" {
                    size_label(status.needed_bytes)
                } else {
                    format!(
                        "读取 {} · {} 个文件",
                        size_label(status.needed_bytes),
                        status.needed_files
                    )
                };
                self.text(&info, bounds(270, 411, 670, 26), 15, MUTED, false, false);
            }
            self.button(
                app,
                bounds(270, 465, 146, 40),
                "安装所选包",
                Action::Apply,
                idle && status.issue.is_none(),
                Button::Primary,
            );
            self.button(
                app,
                bounds(430, 465, 100, 40),
                "取消选择",
                Action::CancelPackage,
                idle,
                Button::Quiet,
            );
        } else {
            self.text(
                &format!("已安装 · {}", app.title),
                bounds(270, 329, 668, 24),
                14,
                MUTED,
                false,
                false,
            );
            let available = app
                .status
                .as_ref()
                .is_some_and(|status| status.program_update);
            let (title, detail) = match &app.status {
                Some(status) if status.program_update => (
                    status.program.clone().unwrap_or_default(),
                    format!(
                        "{} · {} 个文件",
                        size_label(status.program_bytes),
                        status.program_files
                    ),
                ),
                Some(_) => ("程序已是当前版本".to_owned(), String::new()),
                None if !app.installed => ("等待安装".to_owned(), String::new()),
                None => ("尚未检查更新".to_owned(), String::new()),
            };
            self.text(&title, bounds(270, 365, 670, 38), 23, TEXT, true, false);
            self.text(&detail, bounds(270, 411, 670, 26), 15, MUTED, false, false);
            self.button(
                app,
                bounds(270, 465, 146, 40),
                "更新程序",
                Action::Update,
                idle && available,
                Button::Primary,
            );
        }
    }

    fn pager(&self, app: &mut App, count: usize) {
        if count <= PAGE_SIZE {
            return;
        }
        self.button(
            app,
            bounds(794, 537, 79, 32),
            "上一页",
            Action::Previous,
            app.offset > 0,
            Button::Quiet,
        );
        self.button(
            app,
            bounds(885, 537, 79, 32),
            "下一页",
            Action::Next,
            app.offset + PAGE_SIZE < count,
            Button::Quiet,
        );
    }

    fn mods(&self, app: &mut App) {
        self.title("模组");
        let idle = app.pending.is_none();
        let mutable = idle && app.game.is_none() && app.installed;
        for (x, view, label) in [
            (246, ModsView::Installed, "已安装"),
            (363, ModsView::Catalog, "内容包"),
        ] {
            self.button(
                app,
                bounds(x, 96, 108, 36),
                label,
                Action::ModsView(view),
                idle && app.installed,
                if app.mods_view == view {
                    Button::Selected
                } else {
                    Button::Quiet
                },
            );
        }
        if app.mods_view == ModsView::Installed {
            self.button(
                app,
                bounds(835, 96, 131, 36),
                "导入模组",
                Action::ImportMod,
                mutable,
                Button::Primary,
            );
            let rows: Vec<_> = app
                .mods
                .iter()
                .skip(app.offset)
                .take(PAGE_SIZE)
                .cloned()
                .collect();
            if rows.is_empty() {
                self.text(
                    "暂无已安装模组",
                    bounds(248, 184, 710, 44),
                    18,
                    MUTED,
                    false,
                    false,
                );
            }
            for (i, item) in rows.into_iter().enumerate() {
                let y = 154 + i as i32 * 88;
                self.card(bounds(246, y, 720, 72), CARD, BORDER, 15);
                self.text(
                    &item.name,
                    bounds(266, y + 8, 420, 27),
                    17,
                    TEXT,
                    true,
                    false,
                );
                self.text(
                    &format!(
                        "v{} · {}",
                        item.version,
                        if item.enabled {
                            "已启用"
                        } else {
                            "已停用"
                        }
                    ),
                    bounds(266, y + 40, 420, 20),
                    13,
                    if item.enabled { GREEN } else { MUTED },
                    false,
                    false,
                );
                self.button(
                    app,
                    bounds(741, y + 17, 96, 37),
                    if item.enabled { "停用" } else { "启用" },
                    Action::ToggleMod(item.id.clone(), !item.enabled),
                    mutable,
                    Button::Quiet,
                );
                self.button(
                    app,
                    bounds(849, y + 17, 96, 37),
                    "移除",
                    Action::RemoveMod(item.id),
                    mutable,
                    Button::Quiet,
                );
            }
            self.pager(app, app.mods.len());
        } else {
            self.button(
                app,
                bounds(835, 96, 131, 36),
                "刷新目录",
                Action::Check,
                idle && app.installed,
                Button::Quiet,
            );
            let contents = app
                .status
                .as_ref()
                .map(|status| status.contents.clone())
                .unwrap_or_default();
            if contents.is_empty() {
                self.text(
                    "暂无可用内容包",
                    bounds(248, 184, 710, 44),
                    18,
                    MUTED,
                    false,
                    false,
                );
            }
            for (i, item) in contents.iter().skip(app.offset).take(PAGE_SIZE).enumerate() {
                let y = 154 + i as i32 * 88;
                self.card(bounds(246, y, 720, 72), CARD, BORDER, 15);
                self.text(
                    &item.title,
                    bounds(266, y + 8, 460, 27),
                    17,
                    TEXT,
                    true,
                    false,
                );
                self.text(
                    &format!("v{} · {}", item.version, size_label(item.bytes)),
                    bounds(266, y + 40, 460, 21),
                    13,
                    MUTED,
                    false,
                    false,
                );
                let label = if item.available {
                    if item.installed.is_some() {
                        "更新内容"
                    } else {
                        "安装内容"
                    }
                } else if item.installed.is_some_and(|v| v >= item.version) {
                    "已安装"
                } else if item.requires_program_update {
                    "需更新程序"
                } else {
                    "暂不可用"
                };
                self.button(
                    app,
                    bounds(817, y + 17, 128, 37),
                    label,
                    Action::Content(item.id.clone()),
                    mutable && item.available,
                    Button::Quiet,
                );
            }
            self.pager(app, contents.len());
        }
    }

    fn bots(&self, app: &mut App) {
        self.title("人机配置");
        let idle = app.pending.is_none();
        self.button(
            app,
            bounds(835, 36, 131, 33),
            "刷新列表",
            Action::RefreshBots,
            idle && app.local && app.installed,
            Button::Quiet,
        );
        let Some(bots) = app.bots.clone() else {
            self.text(
                if app.local {
                    "启动本地游戏后可管理人机。"
                } else {
                    "仅本地服务端支持人机配置。"
                },
                bounds(246, 129, 711, 46),
                17,
                MUTED,
                false,
                false,
            );
            return;
        };
        for (i, bot) in bots.iter().skip(app.offset).take(PAGE_SIZE).enumerate() {
            let y = 102 + i as i32 * 71;
            let selected = Some(bot.uid) == app.bot_uid;
            self.card(
                bounds(246, y, 720, 60),
                CARD,
                if selected { ACCENT } else { BORDER },
                15,
            );
            self.text(
                &bot.name,
                bounds(265, y + 7, 353, 25),
                16,
                TEXT,
                true,
                false,
            );
            let strength = STRENGTHS
                .iter()
                .find(|(key, _)| *key == bot.strength)
                .map_or(bot.strength.as_str(), |(_, v)| *v);
            let style = STYLES
                .iter()
                .find(|(key, _)| *key == bot.style)
                .map_or(bot.style.as_str(), |(_, v)| *v);
            self.text(
                &format!("Lv.{} · {strength} · {style}", bot.level),
                bounds(266, y + 32, 450, 18),
                13,
                MUTED,
                false,
                false,
            );
            self.button(
                app,
                bounds(848, y + 12, 96, 36),
                if selected { "已选中" } else { "选择" },
                Action::SelectBot(bot.uid),
                idle,
                if selected {
                    Button::Selected
                } else {
                    Button::Quiet
                },
            );
        }
        self.card(bounds(246, 402, 720, 118), CARD, BORDER, 17);
        self.text(
            &format!("{} 个人机", bots.len()),
            bounds(267, 419, 334, 26),
            16,
            TEXT,
            true,
            false,
        );
        self.button(
            app,
            bounds(267, 464, 118, 35),
            &format!("强度 · {}", STRENGTHS[app.strength].1),
            Action::BotStrength,
            idle,
            Button::Quiet,
        );
        self.button(
            app,
            bounds(398, 464, 118, 35),
            &format!("流派 · {}", STYLES[app.style].1),
            Action::BotStyle,
            idle,
            Button::Quiet,
        );
        self.button(
            app,
            bounds(670, 464, 126, 35),
            "保存所选",
            Action::Configure,
            idle && app.bot_uid.is_some(),
            Button::Quiet,
        );
        self.button(
            app,
            bounds(811, 464, 134, 35),
            "添加 4 个",
            Action::Generate,
            idle,
            Button::Primary,
        );
        self.pager(app, bots.len());
    }

    fn tools(&self, app: &mut App) {
        self.title("存档与日志");
        let enabled = app.installed && app.pending.is_none();
        self.card(bounds(246, 104, 720, 145), CARD, BORDER, 18);
        self.text("存档", bounds(270, 125, 670, 34), 23, TEXT, true, false);
        self.text(
            "切换、备份、导入与导出",
            bounds(270, 168, 475, 24),
            14,
            MUTED,
            false,
            false,
        );
        self.button(
            app,
            bounds(788, 185, 153, 41),
            "打开存档管理",
            Action::Savings,
            enabled,
            Button::Primary,
        );
        self.card(bounds(246, 274, 720, 166), CARD, BORDER, 18);
        self.text("日志", bounds(270, 295, 670, 34), 23, TEXT, true, false);
        self.text(
            "客户端与本地服务端",
            bounds(270, 335, 438, 24),
            14,
            MUTED,
            false,
            false,
        );
        self.button(
            app,
            bounds(622, 376, 153, 40),
            "打开日志目录",
            Action::OpenLogs,
            enabled,
            Button::Quiet,
        );
        self.button(
            app,
            bounds(788, 376, 153, 40),
            "导出日志 ZIP",
            Action::ExportLogs,
            enabled,
            Button::Primary,
        );
    }
}

fn choose_file(window: HWND, save: bool) -> Option<PathBuf> {
    let filter = wide("ZIP 文件 (*.zip)\0*.zip\0");
    let extension = wide("zip");
    let mut file = vec![0u16; 32768];
    if save {
        let name = wide("Bnsm-Logs.zip");
        file[..name.len()].copy_from_slice(&name);
    }
    let mut chooser = OPENFILENAMEW {
        lStructSize: size_of::<OPENFILENAMEW>() as u32,
        hwndOwner: window,
        lpstrFilter: filter.as_ptr(),
        lpstrFile: file.as_mut_ptr(),
        nMaxFile: file.len() as u32,
        lpstrDefExt: extension.as_ptr(),
        Flags: OFN_EXPLORER
            | OFN_NOCHANGEDIR
            | OFN_PATHMUSTEXIST
            | if save {
                OFN_OVERWRITEPROMPT
            } else {
                OFN_FILEMUSTEXIST
            },
        ..unsafe { zeroed() }
    };
    let success = unsafe {
        if save {
            GetSaveFileNameW(&mut chooser)
        } else {
            GetOpenFileNameW(&mut chooser)
        }
    };
    if success == 0 {
        return None;
    }
    let end = file.iter().position(|&n| n == 0).unwrap_or(file.len());
    Some(PathBuf::from(OsString::from_wide(&file[..end])))
}

unsafe fn effect(window: HWND, state: *mut App, effect: Effect) {
    enum Outcome {
        Apply(Work),
        Preview(PathBuf),
        None,
    }
    let outcome = match effect {
        Effect::Browse => choose_file(window, false).map_or(Outcome::None, Outcome::Preview),
        Effect::Mod => choose_file(window, false)
            .map_or(Outcome::None, |path| Outcome::Apply(Work::ImportMod(path))),
        Effect::Export => choose_file(window, true)
            .map_or(Outcome::None, |path| Outcome::Apply(Work::Export(path))),
        Effect::Remove(id) => {
            let choice = unsafe {
                MessageBoxW(
                    window,
                    wide("移除所选模组？可重新导入原 ZIP。").as_ptr(),
                    wide("移除模组").as_ptr(),
                    MB_OKCANCEL | MB_ICONQUESTION,
                )
            };
            if choice == IDOK {
                Outcome::Apply(Work::ChangeMod(id, "remove"))
            } else {
                Outcome::None
            }
        }
        Effect::Error(message) => {
            unsafe {
                MessageBoxW(
                    window,
                    wide(&message).as_ptr(),
                    wide("操作详情").as_ptr(),
                    MB_OK | MB_ICONINFORMATION,
                );
            }
            Outcome::None
        }
        Effect::Open(path) => {
            use std::os::windows::ffi::OsStrExt;
            let name: Vec<_> = OsStr::new(&path).encode_wide().chain(Some(0)).collect();
            let status = unsafe {
                ShellExecuteW(
                    window,
                    wide("open").as_ptr(),
                    name.as_ptr(),
                    null(),
                    null(),
                    SW_SHOWNORMAL,
                )
            };
            if status as isize <= 32 {
                unsafe {
                    (*state).fail("无法打开日志目录。");
                }
            }
            Outcome::None
        }
    };
    let app = unsafe { &mut *state };
    match outcome {
        Outcome::Apply(work) => app.work(work),
        Outcome::Preview(path) => app.preview(path),
        Outcome::None => {}
    }
}

unsafe fn dropped(drop: HDROP) -> Result<PathBuf> {
    let result = (|| {
        ensure!(
            unsafe { DragQueryFileW(drop, u32::MAX, null_mut(), 0) } == 1,
            "请一次拖入一个 ZIP。"
        );
        let len = unsafe { DragQueryFileW(drop, 0, null_mut(), 0) };
        ensure!(len > 0, "无法读取拖入的文件。");
        let mut path = vec![0u16; len as usize + 1];
        ensure!(
            unsafe { DragQueryFileW(drop, 0, path.as_mut_ptr(), path.len() as u32) } == len,
            "无法读取拖入的文件。"
        );
        Ok(PathBuf::from(OsString::from_wide(&path[..len as usize])))
    })();
    unsafe {
        DragFinish(drop);
    }
    result
}

unsafe extern "system" fn window_proc(window: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    unsafe {
        if msg == WM_NCCREATE {
            let create = &*(lp as *const CREATESTRUCTW);
            SetWindowLongPtrW(window, GWLP_USERDATA, create.lpCreateParams as isize);
            return DefWindowProcW(window, msg, wp, lp);
        }
        let state = GetWindowLongPtrW(window, GWLP_USERDATA) as *mut App;
        let Some(app) = state.as_mut() else {
            return DefWindowProcW(window, msg, wp, lp);
        };
        match msg {
            WM_PRINTCLIENT => {
                Screen {
                    dc: wp as HDC,
                    dpi: app.dpi,
                }
                .paint(app);
                0
            }
            WM_PAINT => {
                let mut paint: PAINTSTRUCT = zeroed();
                let target = BeginPaint(window, &mut paint);
                let mut b: RECT = zeroed();
                GetClientRect(window, &mut b);
                let dc = CreateCompatibleDC(target);
                let bitmap = CreateCompatibleBitmap(target, b.right, b.bottom);
                let selected = SelectObject(dc, bitmap);
                Screen { dc, dpi: app.dpi }.paint(app);
                BitBlt(target, 0, 0, b.right, b.bottom, dc, 0, 0, SRCCOPY);
                SelectObject(dc, selected);
                DeleteObject(bitmap);
                DeleteDC(dc);
                EndPaint(window, &paint);
                0
            }
            WM_ERASEBKGND => 1,
            WM_TIMER => {
                if app.refresh() {
                    InvalidateRect(window, null(), 0);
                }
                0
            }
            WM_DROPFILES => {
                match dropped(wp as HDROP) {
                    Ok(path) => app.preview(path),
                    Err(error) => app.fail(error),
                }
                InvalidateRect(window, null(), 0);
                0
            }
            WM_LBUTTONDOWN | WM_LBUTTONUP => {
                let p = POINT {
                    x: lp as i16 as i32,
                    y: (lp >> 16) as i16 as i32,
                };
                let hit = app
                    .buttons
                    .iter()
                    .find(|(r, _)| PtInRect(r, p) != 0)
                    .map(|(_, action)| action.clone());
                let effect_to_run = if msg == WM_LBUTTONDOWN {
                    app.pressed = hit.clone();
                    app.focus = hit;
                    None
                } else if app.pressed.take() == hit {
                    hit.and_then(|action| app.action(action))
                } else {
                    None
                };
                if let Some(next) = effect_to_run {
                    effect(window, state, next);
                }
                InvalidateRect(window, null(), 0);
                0
            }
            WM_KEYDOWN if wp == 9 || wp == 13 || wp == 32 => {
                let next = if wp == 9 && !app.buttons.is_empty() {
                    let index = app
                        .buttons
                        .iter()
                        .position(|(_, a)| Some(a) == app.focus.as_ref())
                        .map_or(0, |i| (i + 1) % app.buttons.len());
                    app.focus = Some(app.buttons[index].1.clone());
                    None
                } else if let Some(action) = app.focus.clone()
                    && app.buttons.iter().any(|(_, a)| *a == action)
                {
                    app.action(action)
                } else {
                    None
                };
                if let Some(next) = next {
                    effect(window, state, next);
                }
                InvalidateRect(window, null(), 0);
                0
            }
            WM_CLOSE if app.pending.is_some() => {
                app.fail("请等待当前操作完成。");
                InvalidateRect(window, null(), 0);
                0
            }
            WM_DESTROY => {
                DragAcceptFiles(window, 0);
                KillTimer(window, 1);
                PostQuitMessage(0);
                0
            }
            _ => DefWindowProcW(window, msg, wp, lp),
        }
    }
}

pub fn message(text: &str) {
    unsafe {
        MessageBoxW(
            null_mut(),
            wide(text).as_ptr(),
            wide("战斗吧剑灵").as_ptr(),
            MB_OK | MB_ICONERROR,
        );
    }
}

pub fn run(launcher: Launcher, incoming: Option<&Path>) -> Result<()> {
    let title = launcher.titles()?;
    let installed = launcher.installed();
    let mut app = Box::new(App {
        launcher,
        installed,
        title,
        connection: String::new(),
        local: true,
        status: None,
        package: None,
        mods: vec![],
        mods_view: ModsView::Installed,
        bots: None,
        bot_uid: None,
        strength: 1,
        style: 0,
        message: String::new(),
        error: false,
        page: Page::Home,
        offset: 0,
        pending: None,
        game: None,
        settings: None,
        buttons: vec![],
        focus: None,
        pressed: None,
        dpi: 96,
    });
    app.sync_connection();
    if let Some(file) = incoming {
        app.preview(file.to_owned());
    }
    unsafe {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_SYSTEM_AWARE);
        app.dpi = GetDpiForSystem().max(96) as i32;
        let class = wide("BnsmRustLauncher");
        let instance = GetModuleHandleW(null());
        let definition = WNDCLASSW {
            lpfnWndProc: Some(window_proc),
            hInstance: instance,
            lpszClassName: class.as_ptr(),
            hCursor: LoadCursorW(null_mut(), IDC_ARROW),
            hIcon: LoadIconW(instance, 101usize as *const u16),
            ..zeroed()
        };
        ensure!(RegisterClassW(&definition) != 0, "无法创建启动器窗口。");
        let style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
        let mut window_size = bounds(0, 0, WIDTH * app.dpi / 96, HEIGHT * app.dpi / 96);
        AdjustWindowRectEx(&mut window_size, style, 0, 0);
        let window = CreateWindowExW(
            0,
            class.as_ptr(),
            wide("战斗吧剑灵 · 启动器").as_ptr(),
            style,
            CW_USEDEFAULT,
            CW_USEDEFAULT,
            window_size.right - window_size.left,
            window_size.bottom - window_size.top,
            null_mut(),
            null_mut(),
            instance,
            (&mut *app as *mut App).cast(),
        );
        ensure!(!window.is_null(), "无法创建启动器窗口。");
        let dark: i32 = 1;
        DwmSetWindowAttribute(
            window,
            20,
            (&dark as *const i32).cast(),
            size_of::<i32>() as u32,
        );
        DragAcceptFiles(window, 1);
        SetTimer(window, 1, 120, None);
        ShowWindow(window, SW_SHOW);
        let mut event = zeroed();
        while GetMessageW(&mut event, null_mut(), 0, 0) > 0 {
            TranslateMessage(&event);
            DispatchMessageW(&event);
        }
    }
    Ok(())
}
