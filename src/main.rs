#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod engine;
mod net;
mod perf;
mod skin;
mod storage;

use std::sync::mpsc::{self, Receiver};

use eframe::egui::{self, Color32, RichText, Stroke};
use engine::RenderNode;
use mimalloc::MiMalloc;
use net::{FetchResponse, NetEngine};
use storage::BrowserData;
use url::Url;

#[global_allocator]
static GLOBAL: MiMalloc = MiMalloc;

struct Tab {
    id: u64,
    title: String,
    url: String,
    history: Vec<String>,
    history_idx: usize,
    nodes: Vec<RenderNode>,
    has_login_form: bool,
    loading: bool,
    elapsed_ms: u128,
    bytes: usize,
    error: Option<String>,
}

impl Tab {
    fn new_internal(id: u64, url: &str) -> Self {
        Self {
            id,
            title: internal_title(url).to_string(),
            url: url.to_string(),
            history: vec![url.to_string()],
            history_idx: 0,
            nodes: Vec::new(),
            has_login_form: false,
            loading: false,
            elapsed_ms: 0,
            bytes: 0,
            error: None,
        }
    }
}

struct HydrogenApp {
    net: NetEngine,
    rx: Receiver<FetchResponse>,
    data: BrowserData,
    tabs: Vec<Tab>,
    active_tab: usize,
    next_tab_id: u64,
    omnibox: String,
    home_search: String,
    history_filter: String,
    pw_site: String,
    pw_user: String,
    pw_pass: String,
    pw_revealed: Option<usize>,
    focus_omnibox: bool,
    pending_nav: Option<String>,
}

impl HydrogenApp {
    fn new(initial_url: Option<String>) -> Self {
        let (tx, rx) = mpsc::channel();
        let net = NetEngine::new(tx);
        let data = BrowserData::load();
        let tab = Tab::new_internal(1, "hydrogen://start");
        let omnibox = initial_url
            .clone()
            .unwrap_or_else(|| "hydrogen://start".to_string());

        Self {
            net,
            rx,
            data,
            tabs: vec![tab],
            active_tab: 0,
            next_tab_id: 2,
            omnibox,
            home_search: String::new(),
            history_filter: String::new(),
            pw_site: String::new(),
            pw_user: String::new(),
            pw_pass: String::new(),
            pw_revealed: None,
            focus_omnibox: false,
            pending_nav: initial_url,
        }
    }

    fn navigate(&mut self, raw_input: &str, push_history: bool, ctx: &egui::Context) {
        let target = normalize_input(raw_input);
        self.omnibox = target.clone();

        let tab = &mut self.tabs[self.active_tab];
        if push_history && tab.history.get(tab.history_idx) != Some(&target) {
            tab.history.truncate(tab.history_idx + 1);
            tab.history.push(target.clone());
            tab.history_idx = tab.history.len() - 1;
        }

        if target.starts_with("hydrogen://") {
            tab.url = target.clone();
            tab.title = internal_title(&target).to_string();
            tab.nodes.clear();
            tab.has_login_form = false;
            tab.loading = false;
            tab.error = None;
            tab.elapsed_ms = 0;
            tab.bytes = 0;
            return;
        }

        tab.url = target.clone();
        tab.loading = true;
        tab.error = None;
        let id = tab.id;
        self.net.fetch(id, target, ctx.clone());
    }

    fn new_tab(&mut self, url: &str) {
        let id = self.next_tab_id;
        self.next_tab_id += 1;
        self.tabs.push(Tab::new_internal(id, url));
        self.active_tab = self.tabs.len() - 1;
        self.omnibox = self.tabs[self.active_tab].url.clone();
        self.focus_omnibox = true;
    }

    fn close_tab(&mut self, idx: usize) {
        if self.tabs.len() == 1 {
            let id = self.next_tab_id;
            self.next_tab_id += 1;
            self.tabs[0] = Tab::new_internal(id, "hydrogen://start");
            self.active_tab = 0;
            self.omnibox = self.tabs[0].url.clone();
            return;
        }
        self.tabs.remove(idx);
        if self.active_tab >= self.tabs.len() {
            self.active_tab = self.tabs.len() - 1;
        }
        self.omnibox = self.tabs[self.active_tab].url.clone();
    }

    fn poll_network(&mut self) {
        while let Ok(resp) = self.rx.try_recv() {
            if let Some((idx, tab)) = self
                .tabs
                .iter_mut()
                .enumerate()
                .find(|(_, t)| t.id == resp.tab_id)
            {
                tab.loading = false;
                tab.url = resp.final_url.clone();
                tab.title = resp.title.clone();
                tab.nodes = resp.nodes;
                tab.has_login_form = resp.has_login_form;
                tab.elapsed_ms = resp.elapsed_ms;
                tab.bytes = resp.bytes;
                tab.error = resp.error.clone();

                if resp.error.is_none() {
                    self.data.record_visit(&resp.final_url, &resp.title);
                }
                if resp.has_login_form {
                    if let Ok(u) = Url::parse(&resp.final_url) {
                        if let Some(host) = u.host_str() {
                            self.pw_site = host.to_string();
                        }
                    }
                }
                if idx == self.active_tab {
                    self.omnibox = tab.url.clone();
                }
            }
        }
    }
}

impl eframe::App for HydrogenApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        if let Some(url) = self.pending_nav.take() {
            self.navigate(&url, true, ctx);
        }
        self.poll_network();

        ctx.input(|i| {
            if i.modifiers.ctrl && i.key_pressed(egui::Key::T) {
                self.new_tab("hydrogen://start");
            }
            if i.modifiers.ctrl && i.key_pressed(egui::Key::W) {
                self.close_tab(self.active_tab);
            }
            if i.modifiers.ctrl && i.key_pressed(egui::Key::L) {
                self.focus_omnibox = true;
            }
            if i.modifiers.ctrl && i.key_pressed(egui::Key::H) {
                self.navigate("hydrogen://history", true, ctx);
            }
            if (i.modifiers.ctrl && i.key_pressed(egui::Key::R)) || i.key_pressed(egui::Key::F5) {
                let current = self.tabs[self.active_tab].url.clone();
                self.navigate(&current, false, ctx);
            }
        });

        let mut nav_target: Option<(String, bool)> = None;
        let mut switch_to: Option<usize> = None;
        let mut close_idx: Option<usize> = None;
        let mut open_new_tab = false;

        self.render_chrome(ctx, &mut nav_target, &mut switch_to, &mut close_idx, &mut open_new_tab);

        if open_new_tab {
            self.new_tab("hydrogen://start");
        }
        if let Some(idx) = switch_to {
            self.active_tab = idx;
            self.omnibox = self.tabs[idx].url.clone();
        }
        if let Some(idx) = close_idx {
            self.close_tab(idx);
        }

        // Main Viewport
        egui::CentralPanel::default()
            .frame(
                egui::Frame::new()
                    .fill(Color32::from_rgb(9, 12, 18))
                    .inner_margin(egui::Margin::symmetric(36, 24)),
            )
            .show(ctx, |ui| {
                let current_url = self.tabs[self.active_tab].url.clone();

                match current_url.as_str() {
                    "hydrogen://start" => self.render_home_page(ui, &mut nav_target),
                    "hydrogen://history" => self.render_history_page(ui, &mut nav_target),
                    "hydrogen://bookmarks" => self.render_bookmarks_page(ui, &mut nav_target),
                    "hydrogen://passwords" => self.render_passwords_page(ui),
                    _ => self.render_web_page(ui, &mut nav_target),
                }
            });

        if let Some((url, push)) = nav_target {
            self.navigate(&url, push, ctx);
        }
    }
}

impl HydrogenApp {
    fn render_history_page(&mut self, ui: &mut egui::Ui, nav_target: &mut Option<(String, bool)>) {
        ui.horizontal(|ui| {
            ui.label(RichText::new("Browsing History").size(24.0).strong().color(Color32::WHITE));
            ui.add_space(16.0);
            ui.add(
                egui::TextEdit::singleline(&mut self.history_filter)
                    .hint_text("Filter history..."),
            );
            if ui.button("Clear History").clicked() {
                self.data.history.clear();
                self.data.save();
            }
        });
        ui.add_space(12.0);
        ui.separator();
        ui.add_space(8.0);

        let filter = self.history_filter.to_lowercase();
        egui::ScrollArea::vertical().show(ui, |ui| {
            if self.data.history.is_empty() {
                ui.label(
                    RichText::new("No browsing history yet.")
                        .color(Color32::from_rgb(100, 116, 139)),
                );
                return;
            }
            for item in &self.data.history {
                if !filter.is_empty()
                    && !item.title.to_lowercase().contains(&filter)
                    && !item.url.to_lowercase().contains(&filter)
                {
                    continue;
                }
                ui.horizontal(|ui| {
                    ui.label(
                        RichText::new(storage::format_relative_time(item.visited_unix))
                            .size(12.0)
                            .color(Color32::from_rgb(100, 116, 139)),
                    );
                    if ui
                        .link(
                            RichText::new(&item.title)
                                .size(14.0)
                                .color(Color32::from_rgb(56, 189, 248)),
                        )
                        .clicked()
                    {
                        *nav_target = Some((item.url.clone(), true));
                    }
                    ui.label(
                        RichText::new(truncate(&item.url, 60))
                            .size(12.0)
                            .color(Color32::from_rgb(148, 163, 184)),
                    );
                });
                ui.add_space(4.0);
            }
        });
    }

    fn render_bookmarks_page(
        &mut self,
        ui: &mut egui::Ui,
        nav_target: &mut Option<(String, bool)>,
    ) {
        ui.label(RichText::new("Bookmarks").size(24.0).strong().color(Color32::WHITE));
        ui.add_space(12.0);
        ui.separator();
        ui.add_space(8.0);

        let mut remove_idx: Option<usize> = None;
        egui::ScrollArea::vertical().show(ui, |ui| {
            if self.data.bookmarks.is_empty() {
                ui.label(
                    RichText::new("No bookmarks saved yet. Click ★ in the address bar on any site.")
                        .color(Color32::from_rgb(100, 116, 139)),
                );
                return;
            }
            for (idx, bm) in self.data.bookmarks.iter().enumerate() {
                ui.horizontal(|ui| {
                    if ui
                        .link(
                            RichText::new(&bm.title)
                                .size(14.5)
                                .color(Color32::from_rgb(56, 189, 248)),
                        )
                        .clicked()
                    {
                        *nav_target = Some((bm.url.clone(), true));
                    }
                    ui.label(
                        RichText::new(&bm.url)
                            .size(12.0)
                            .color(Color32::from_rgb(148, 163, 184)),
                    );
                    if ui.small_button("Remove").clicked() {
                        remove_idx = Some(idx);
                    }
                });
                ui.add_space(4.0);
            }
        });

        if let Some(idx) = remove_idx {
            self.data.bookmarks.remove(idx);
            self.data.save();
        }
    }

    fn render_passwords_page(&mut self, ui: &mut egui::Ui) {
        ui.label(
            RichText::new("Password Manager")
                .size(24.0)
                .strong()
                .color(Color32::WHITE),
        );
        ui.label(
            RichText::new("Saved locally in %APPDATA%\\HydrogenBrowser\\profile.json")
                .size(12.0)
                .color(Color32::from_rgb(100, 116, 139)),
        );
        ui.add_space(12.0);

        // Add Password Form
        egui::Frame::new()
            .fill(Color32::from_rgb(16, 21, 31))
            .stroke(Stroke::new(1.0, Color32::from_rgb(30, 39, 56)))
            .corner_radius(8.0)
            .inner_margin(12.0)
            .show(ui, |ui| {
                ui.horizontal(|ui| {
                    ui.add(
                        egui::TextEdit::singleline(&mut self.pw_site)
                            .hint_text("Site (e.g. github.com)"),
                    );
                    ui.add(
                        egui::TextEdit::singleline(&mut self.pw_user)
                            .hint_text("Username / Email"),
                    );
                    ui.add(
                        egui::TextEdit::singleline(&mut self.pw_pass)
                            .password(true)
                            .hint_text("Password"),
                    );
                    if ui.button("Save Login").clicked() {
                        let site = std::mem::take(&mut self.pw_site);
                        let user = std::mem::take(&mut self.pw_user);
                        let pass = std::mem::take(&mut self.pw_pass);
                        self.data.add_password(site, user, pass);
                    }
                });
            });

        ui.add_space(14.0);
        ui.separator();
        ui.add_space(8.0);

        let mut delete_idx: Option<usize> = None;
        egui::ScrollArea::vertical().show(ui, |ui| {
            if self.data.passwords.is_empty() {
                ui.label(
                    RichText::new("No saved passwords yet.")
                        .color(Color32::from_rgb(100, 116, 139)),
                );
                return;
            }
            for (idx, entry) in self.data.passwords.iter().enumerate() {
                let is_revealed = self.pw_revealed == Some(idx);
                ui.horizontal(|ui| {
                    ui.label(
                        RichText::new(&entry.site)
                            .strong()
                            .color(Color32::from_rgb(56, 189, 248)),
                    );
                    ui.label(RichText::new(&entry.username).color(Color32::WHITE));
                    let pw_text = if is_revealed {
                        entry.password.as_str()
                    } else {
                        "••••••••••"
                    };
                    ui.label(RichText::new(pw_text).monospace());
                    if ui
                        .small_button(if is_revealed { "Hide" } else { "Show" })
                        .clicked()
                    {
                        self.pw_revealed = if is_revealed { None } else { Some(idx) };
                    }
                    if ui.small_button("Copy Pass").clicked() {
                        ui.ctx().copy_text(entry.password.clone());
                    }
                    if ui.small_button("Delete").clicked() {
                        delete_idx = Some(idx);
                    }
                });
                ui.add_space(6.0);
            }
        });

        if let Some(idx) = delete_idx {
            self.data.delete_password(idx);
            self.pw_revealed = None;
        }
    }

    fn render_web_page(&mut self, ui: &mut egui::Ui, nav_target: &mut Option<(String, bool)>) {
        let tab = &self.tabs[self.active_tab];
        if tab.has_login_form {
            egui::Frame::new()
                .fill(Color32::from_rgb(15, 29, 46))
                .stroke(Stroke::new(1.0, Color32::from_rgb(30, 58, 95)))
                .corner_radius(6.0)
                .inner_margin(egui::Margin::symmetric(12, 6))
                .show(ui, |ui| {
                    ui.horizontal(|ui| {
                        ui.label(
                            RichText::new("Login form detected on this page.")
                                .color(Color32::from_rgb(203, 213, 225)),
                        );
                        if ui.button("Save / View Passwords").clicked() {
                            *nav_target = Some(("hydrogen://passwords".to_string(), true));
                        }
                    });
                });
            ui.add_space(8.0);
        }

        if let Some(err) = &tab.error {
            ui.colored_label(Color32::from_rgb(248, 113, 113), err);
            return;
        }

        egui::ScrollArea::vertical()
            .auto_shrink([false, false])
            .show(ui, |ui| {
                ui.set_max_width(920.0);
                for node in &tab.nodes {
                    match node {
                        RenderNode::Heading { level, text } => {
                            let size = match level {
                                1 => 28.0,
                                2 => 22.0,
                                3 => 18.0,
                                _ => 15.5,
                            };
                            ui.add_space(8.0);
                            ui.label(
                                RichText::new(text)
                                    .size(size)
                                    .strong()
                                    .color(Color32::from_rgb(241, 245, 249)),
                            );
                            ui.add_space(4.0);
                        }
                        RenderNode::Paragraph { spans } => {
                            render_spans(ui, spans, nav_target);
                            ui.add_space(6.0);
                        }
                        RenderNode::ListItem {
                            ordered,
                            index,
                            spans,
                        } => {
                            ui.horizontal_wrapped(|ui| {
                                let prefix = if *ordered {
                                    format!("{index}. ")
                                } else {
                                    "• ".to_string()
                                };
                                ui.label(
                                    RichText::new(prefix).color(Color32::from_rgb(56, 189, 248)),
                                );
                                render_spans(ui, spans, nav_target);
                            });
                            ui.add_space(2.0);
                        }
                        RenderNode::CodeBlock { text } => {
                            egui::Frame::new()
                                .fill(Color32::from_rgb(18, 23, 34))
                                .stroke(Stroke::new(1.0, Color32::from_rgb(35, 42, 59)))
                                .inner_margin(10.0)
                                .corner_radius(6.0)
                                .show(ui, |ui| {
                                    ui.label(
                                        RichText::new(text)
                                            .monospace()
                                            .size(13.0)
                                            .color(Color32::from_rgb(203, 213, 225)),
                                    );
                                });
                            ui.add_space(6.0);
                        }
                        RenderNode::Blockquote { text } => {
                            egui::Frame::new()
                                .fill(Color32::from_rgb(15, 21, 32))
                                .inner_margin(10.0)
                                .show(ui, |ui| {
                                    ui.label(
                                        RichText::new(text)
                                            .italics()
                                            .color(Color32::from_rgb(148, 163, 184)),
                                    );
                                });
                            ui.add_space(6.0);
                        }
                        RenderNode::Table { rows } => {
                            egui::Grid::new(ui.next_auto_id())
                                .striped(true)
                                .spacing([14.0, 6.0])
                                .show(ui, |ui| {
                                    for (r_idx, row) in rows.iter().enumerate() {
                                        for cell in row {
                                            let rt = RichText::new(cell).size(13.5);
                                            if r_idx == 0 {
                                                ui.label(rt.strong().color(Color32::WHITE));
                                            } else {
                                                ui.label(
                                                    rt.color(Color32::from_rgb(203, 213, 225)),
                                                );
                                            }
                                        }
                                        ui.end_row();
                                    }
                                });
                            ui.add_space(8.0);
                        }
                        RenderNode::ImageAlt { alt, src } => {
                            let label = if alt.is_empty() {
                                format!("[Image: {src}]")
                            } else {
                                format!("[Image: {alt}]")
                            };
                            ui.label(
                                RichText::new(label)
                                    .size(12.5)
                                    .color(Color32::from_rgb(100, 116, 139)),
                            );
                        }
                        RenderNode::Divider => {
                            ui.separator();
                        }
                    }
                }
            });
    }
}

fn render_spans(
    ui: &mut egui::Ui,
    spans: &[engine::TextSpan],
    nav_target: &mut Option<(String, bool)>,
) {
    ui.horizontal_wrapped(|ui| {
        ui.spacing_mut().item_spacing.x = 0.0;
        for span in spans {
            let mut rt = RichText::new(&span.text).size(15.0);
            if span.bold {
                rt = rt.strong();
            }
            if span.italic {
                rt = rt.italics();
            }
            if span.code {
                rt = rt
                    .monospace()
                    .background_color(Color32::from_rgb(24, 30, 44));
            }
            if let Some(href) = &span.href {
                let link = ui
                    .link(rt.color(Color32::from_rgb(56, 189, 248)))
                    .on_hover_text(href);
                if link.clicked() {
                    *nav_target = Some((href.clone(), true));
                }
            } else {
                ui.label(rt.color(Color32::from_rgb(216, 222, 233)));
            }
        }
    });
}

fn internal_title(url: &str) -> &'static str {
    match url {
        "hydrogen://history" => "History",
        "hydrogen://bookmarks" => "Bookmarks",
        "hydrogen://passwords" => "Passwords",
        _ => "New Tab",
    }
}

fn normalize_input(input: &str) -> String {
    let trimmed = input.trim();
    if trimmed.is_empty() || trimmed == "hydrogen://start" {
        return "hydrogen://start".to_string();
    }
    if trimmed.starts_with("hydrogen://")
        || trimmed.starts_with("http://")
        || trimmed.starts_with("https://")
    {
        return trimmed.to_string();
    }
    if trimmed.contains('.') && !trimmed.contains(' ') {
        return format!("https://{trimmed}");
    }
    let encoded: String = trimmed
        .bytes()
        .map(|b| match b {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'~' => {
                (b as char).to_string()
            }
            b' ' => "+".to_string(),
            _ => format!("%{:02X}", b),
        })
        .collect();
    format!("https://lite.duckduckgo.com/lite/?q={encoded}")
}

fn truncate(s: &str, max_chars: usize) -> String {
    if s.chars().count() <= max_chars {
        s.to_string()
    } else {
        let mut out: String = s.chars().take(max_chars.saturating_sub(1)).collect();
        out.push('…');
        out
    }
}

fn main() -> eframe::Result<()> {
    let args: Vec<String> = std::env::args().collect();
    let high_priority = args.iter().any(|a| a == "--high-priority");
    let initial_url = args.iter().skip(1).find(|a| !a.starts_with("--")).cloned();

    perf::boost_process_priority(high_priority);

    let options = eframe::NativeOptions {
        renderer: eframe::Renderer::Wgpu,
        vsync: true,
        viewport: egui::ViewportBuilder::default()
            .with_title("Hydrogen")
            .with_inner_size([1280.0, 820.0])
            .with_min_inner_size([720.0, 480.0]),
        ..Default::default()
    };

    eframe::run_native(
        "Hydrogen",
        options,
        Box::new(move |cc| {
            skin::apply_theme(&cc.egui_ctx);
            Ok(Box::new(HydrogenApp::new(initial_url)))
        }),
    )
}
