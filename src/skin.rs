//! Hydrogen visual theme: palette, hand-drawn vector icons, tab strip, toolbar and start page.

use eframe::egui::{
    self, pos2, vec2, Align, Align2, Color32, CursorIcon, FontId, Margin, Painter, Pos2, Rect,
    RichText, Sense, Shape, Stroke, Vec2,
};

use crate::{truncate, HydrogenApp};

const BG: Color32 = Color32::from_rgb(10, 14, 20);
const TAB_BAR: Color32 = Color32::from_rgb(13, 16, 23);
const TOOLBAR: Color32 = Color32::from_rgb(18, 26, 40);
const TAB_ACTIVE: Color32 = Color32::from_rgb(28, 36, 52);
const FIELD: Color32 = Color32::from_rgb(11, 15, 23);
const BORDER: Color32 = Color32::from_rgb(38, 48, 68);
const BORDER_HOT: Color32 = Color32::from_rgb(58, 72, 98);
const CARD: Color32 = Color32::from_rgb(17, 23, 33);
const CARD_HOT: Color32 = Color32::from_rgb(23, 31, 45);
const TEXT: Color32 = Color32::from_rgb(226, 232, 240);
const SUBTLE: Color32 = Color32::from_rgb(200, 208, 220);
const MUTED: Color32 = Color32::from_rgb(140, 152, 170);
const ACCENT: Color32 = Color32::from_rgb(70, 160, 250);
const GOLD: Color32 = Color32::from_rgb(250, 204, 21);

pub fn apply_theme(ctx: &egui::Context) {
    let mut v = egui::Visuals::dark();
    v.panel_fill = BG;
    v.window_fill = TAB_BAR;
    v.extreme_bg_color = FIELD;
    v.hyperlink_color = ACCENT;
    v.selection.bg_fill = Color32::from_rgb(37, 99, 170);

    let r = egui::CornerRadius::same(8);
    v.widgets.noninteractive.corner_radius = r;
    v.widgets.inactive.corner_radius = r;
    v.widgets.hovered.corner_radius = r;
    v.widgets.active.corner_radius = r;

    v.widgets.inactive.weak_bg_fill = Color32::from_rgb(22, 30, 45);
    v.widgets.inactive.bg_fill = Color32::from_rgb(22, 30, 45);
    v.widgets.inactive.bg_stroke = Stroke::new(1.0, BORDER);
    v.widgets.hovered.weak_bg_fill = Color32::from_rgb(30, 40, 60);
    v.widgets.hovered.bg_fill = Color32::from_rgb(30, 40, 60);
    v.widgets.hovered.bg_stroke = Stroke::new(1.0, BORDER_HOT);
    ctx.set_visuals(v);

    ctx.style_mut(|s| {
        s.spacing.item_spacing = vec2(8.0, 6.0);
        s.spacing.button_padding = vec2(10.0, 5.0);
    });
}

#[derive(Clone, Copy)]
enum Icon {
    Back,
    Forward,
    Reload,
    Home,
    Close,
    Plus,
}

fn draw_icon(p: &Painter, icon: Icon, c: Pos2, s: Stroke) {
    let pt = |dx: f32, dy: f32| pos2(c.x + dx, c.y + dy);
    match icon {
        Icon::Back => {
            p.line_segment([pt(6.0, 0.0), pt(-6.0, 0.0)], s);
            p.line_segment([pt(-6.0, 0.0), pt(-1.0, -5.0)], s);
            p.line_segment([pt(-6.0, 0.0), pt(-1.0, 5.0)], s);
        }
        Icon::Forward => {
            p.line_segment([pt(-6.0, 0.0), pt(6.0, 0.0)], s);
            p.line_segment([pt(6.0, 0.0), pt(1.0, -5.0)], s);
            p.line_segment([pt(6.0, 0.0), pt(1.0, 5.0)], s);
        }
        Icon::Reload => {
            let r = 6.0_f32;
            let pts: Vec<Pos2> = (0..=14)
                .map(|i| {
                    let a = (40.0 + i as f32 * 20.0).to_radians();
                    pt(r * a.cos(), -r * a.sin())
                })
                .collect();
            p.add(Shape::line(pts, s));
            let a = 320.0_f32.to_radians();
            let e = pt(r * a.cos(), -r * a.sin());
            let t = vec2(-a.sin(), -a.cos());
            let rot = |v: Vec2, ang: f32| {
                vec2(
                    v.x * ang.cos() - v.y * ang.sin(),
                    v.x * ang.sin() + v.y * ang.cos(),
                )
            };
            p.line_segment([e, e - rot(t, 0.6) * 4.5], s);
            p.line_segment([e, e - rot(t, -0.6) * 4.5], s);
        }
        Icon::Home => {
            p.add(Shape::line(
                vec![pt(-7.0, 0.5), pt(0.0, -6.0), pt(7.0, 0.5)],
                s,
            ));
            p.add(Shape::line(
                vec![pt(-5.0, -1.0), pt(-5.0, 6.0), pt(5.0, 6.0), pt(5.0, -1.0)],
                s,
            ));
        }
        Icon::Close => {
            p.line_segment([pt(-4.0, -4.0), pt(4.0, 4.0)], s);
            p.line_segment([pt(-4.0, 4.0), pt(4.0, -4.0)], s);
        }
        Icon::Plus => {
            p.line_segment([pt(-6.0, 0.0), pt(6.0, 0.0)], s);
            p.line_segment([pt(0.0, -6.0), pt(0.0, 6.0)], s);
        }
    }
}

fn draw_globe(p: &Painter, c: Pos2, col: Color32) {
    let s = Stroke::new(1.2, col);
    p.circle_stroke(c, 6.5, s);
    p.line_segment([pos2(c.x - 6.5, c.y), pos2(c.x + 6.5, c.y)], s);
    let pts: Vec<Pos2> = (0..=24)
        .map(|i| {
            let a = (i as f32 * 15.0).to_radians();
            pos2(c.x + 3.2 * a.cos(), c.y + 6.5 * a.sin())
        })
        .collect();
    p.add(Shape::line(pts, s));
}

fn draw_search(p: &Painter, c: Pos2, col: Color32) {
    let s = Stroke::new(1.5, col);
    p.circle_stroke(pos2(c.x - 1.5, c.y - 1.5), 5.5, s);
    p.line_segment([pos2(c.x + 2.5, c.y + 2.5), pos2(c.x + 7.0, c.y + 7.0)], s);
}

fn draw_star(p: &Painter, c: Pos2, r: f32, filled: bool, col: Color32) {
    let outer: Vec<Pos2> = (0..5)
        .map(|i| {
            let a = (-90.0 + i as f32 * 72.0).to_radians();
            pos2(c.x + r * a.cos(), c.y + r * a.sin())
        })
        .collect();
    let inner: Vec<Pos2> = (0..5)
        .map(|i| {
            let a = (-54.0 + i as f32 * 72.0).to_radians();
            pos2(c.x + r * 0.45 * a.cos(), c.y + r * 0.45 * a.sin())
        })
        .collect();
    if filled {
        p.add(Shape::convex_polygon(inner.clone(), col, Stroke::NONE));
        for i in 0..5 {
            let prev = inner[(i + 4) % 5];
            p.add(Shape::convex_polygon(
                vec![outer[i], inner[i], prev],
                col,
                Stroke::NONE,
            ));
        }
    } else {
        let mut pts = Vec::with_capacity(10);
        for i in 0..5 {
            pts.push(outer[i]);
            pts.push(inner[i]);
        }
        p.add(Shape::closed_line(pts, Stroke::new(1.3, col)));
    }
}

fn icon_button(ui: &mut egui::Ui, icon: Icon, enabled: bool, size: f32) -> egui::Response {
    let sense = if enabled { Sense::click() } else { Sense::hover() };
    let (rect, resp) = ui.allocate_exact_size(Vec2::splat(size), sense);
    if ui.is_rect_visible(rect) {
        let p = ui.painter();
        if enabled && resp.hovered() {
            p.rect_filled(rect, 8.0, Color32::from_rgb(32, 42, 62));
        }
        let col = if !enabled {
            Color32::from_rgb(72, 82, 100)
        } else if resp.hovered() {
            Color32::WHITE
        } else {
            Color32::from_rgb(190, 200, 215)
        };
        draw_icon(p, icon, rect.center(), Stroke::new(1.6, col));
    }
    if enabled {
        resp.on_hover_cursor(CursorIcon::PointingHand)
    } else {
        resp
    }
}

struct Tile {
    name: &'static str,
    domain: &'static str,
    url: &'static str,
    letter: &'static str,
    bg: Color32,
    fg: Color32,
    round: bool,
}

fn tile(ui: &mut egui::Ui, width: f32, t: &Tile) -> bool {
    let (rect, resp) = ui.allocate_exact_size(vec2(width, 54.0), Sense::click());
    let hot = resp.hovered();
    let p = ui.painter_at(rect);
    p.rect_filled(rect, 10.0, if hot { BORDER_HOT } else { BORDER });
    p.rect_filled(rect.shrink(1.0), 9.0, if hot { CARD_HOT } else { CARD });
    let badge = Rect::from_center_size(pos2(rect.left() + 28.0, rect.center().y), Vec2::splat(28.0));
    p.rect_filled(badge, if t.round { 14.0 } else { 6.0 }, t.bg);
    p.text(
        badge.center(),
        Align2::CENTER_CENTER,
        t.letter,
        FontId::proportional(15.0),
        t.fg,
    );
    p.text(
        pos2(rect.left() + 52.0, rect.center().y - 8.0),
        Align2::LEFT_CENTER,
        t.name,
        FontId::proportional(13.5),
        TEXT,
    );
    p.text(
        pos2(rect.left() + 52.0, rect.center().y + 9.0),
        Align2::LEFT_CENTER,
        t.domain,
        FontId::proportional(11.0),
        MUTED,
    );
    resp.on_hover_cursor(CursorIcon::PointingHand).clicked()
}

impl HydrogenApp {
    pub(crate) fn render_chrome(
        &mut self,
        ctx: &egui::Context,
        nav_target: &mut Option<(String, bool)>,
        switch_to: &mut Option<usize>,
        close_idx: &mut Option<usize>,
        open_new_tab: &mut bool,
    ) {
        egui::TopBottomPanel::top("tabs")
            .show_separator_line(false)
            .frame(
                egui::Frame::new()
                    .fill(TAB_BAR)
                    .inner_margin(Margin::symmetric(8, 6)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    ui.spacing_mut().item_spacing.x = 4.0;
                    let n = self.tabs.len();
                    let avail = ui.available_width() - 44.0;
                    let tab_w = (avail / n as f32).clamp(90.0, 230.0);
                    for idx in 0..n {
                        let active = idx == self.active_tab;
                        let (rect, resp) = ui.allocate_exact_size(vec2(tab_w, 30.0), Sense::click());
                        let hot = resp.hovered();
                        let close_rect = Rect::from_center_size(
                            pos2(rect.right() - 16.0, rect.center().y),
                            Vec2::splat(20.0),
                        );
                        let close_resp =
                            ui.interact(close_rect, ui.id().with(("tab_close", idx)), Sense::click());
                        let p = ui.painter_at(rect);
                        if active {
                            p.rect_filled(rect, 8.0, TAB_ACTIVE);
                        } else if hot {
                            p.rect_filled(rect, 8.0, Color32::from_rgb(20, 26, 38));
                        }
                        draw_globe(
                            &p,
                            pos2(rect.left() + 18.0, rect.center().y),
                            if active { SUBTLE } else { MUTED },
                        );
                        let max_chars = ((tab_w - 80.0) / 7.0).max(4.0) as usize;
                        p.text(
                            pos2(rect.left() + 34.0, rect.center().y),
                            Align2::LEFT_CENTER,
                            truncate(&self.tabs[idx].title, max_chars),
                            FontId::proportional(13.0),
                            if active { TEXT } else { MUTED },
                        );
                        if close_resp.hovered() {
                            p.rect_filled(close_rect, 6.0, Color32::from_rgb(45, 56, 80));
                        }
                        draw_icon(
                            &p,
                            Icon::Close,
                            close_rect.center(),
                            Stroke::new(1.3, if close_resp.hovered() { Color32::WHITE } else { MUTED }),
                        );
                        if close_resp.clicked() {
                            *close_idx = Some(idx);
                        } else if resp.clicked() {
                            *switch_to = Some(idx);
                        }
                    }
                    if icon_button(ui, Icon::Plus, true, 30.0).clicked() {
                        *open_new_tab = true;
                    }
                });
            });

        egui::TopBottomPanel::top("toolbar")
            .show_separator_line(false)
            .frame(
                egui::Frame::new()
                    .fill(TOOLBAR)
                    .inner_margin(Margin::symmetric(12, 8)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    ui.spacing_mut().item_spacing.x = 6.0;
                    let (can_back, can_fwd) = {
                        let t = &self.tabs[self.active_tab];
                        (t.history_idx > 0, t.history_idx + 1 < t.history.len())
                    };
                    if icon_button(ui, Icon::Back, can_back, 32.0).clicked() {
                        let tab = &mut self.tabs[self.active_tab];
                        tab.history_idx -= 1;
                        *nav_target = Some((tab.history[tab.history_idx].clone(), false));
                    }
                    if icon_button(ui, Icon::Forward, can_fwd, 32.0).clicked() {
                        let tab = &mut self.tabs[self.active_tab];
                        tab.history_idx += 1;
                        *nav_target = Some((tab.history[tab.history_idx].clone(), false));
                    }
                    if icon_button(ui, Icon::Reload, true, 32.0).clicked() {
                        *nav_target = Some((self.tabs[self.active_tab].url.clone(), false));
                    }
                    if icon_button(ui, Icon::Home, true, 32.0).clicked() {
                        *nav_target = Some(("hydrogen://start".to_string(), true));
                    }
                    ui.add_space(4.0);

                    let bar_w = (ui.available_width() - 300.0).max(180.0);
                    let (bar, _) = ui.allocate_exact_size(vec2(bar_w, 32.0), Sense::hover());
                    ui.painter().rect_filled(bar, 9.0, BORDER);
                    ui.painter().rect_filled(bar.shrink(1.0), 8.0, FIELD);

                    let star_rect =
                        Rect::from_center_size(pos2(bar.right() - 20.0, bar.center().y), Vec2::splat(26.0));
                    let text_rect = Rect::from_min_max(
                        pos2(bar.left() + 12.0, bar.top() + 2.0),
                        pos2(bar.right() - 40.0, bar.bottom() - 2.0),
                    );
                    let edit = ui.put(
                        text_rect,
                        egui::TextEdit::singleline(&mut self.omnibox)
                            .frame(false)
                            .font(FontId::proportional(14.0))
                            .vertical_align(Align::Center)
                            .desired_width(text_rect.width())
                            .hint_text("Search or enter any URL..."),
                    );
                    if self.focus_omnibox {
                        edit.request_focus();
                        self.focus_omnibox = false;
                    }
                    if edit.lost_focus() && ui.input(|i| i.key_pressed(egui::Key::Enter)) {
                        *nav_target = Some((self.omnibox.clone(), true));
                    }

                    let active_url = self.tabs[self.active_tab].url.clone();
                    let active_title = self.tabs[self.active_tab].title.clone();
                    let starred = self.data.is_bookmarked(&active_url);
                    let star_resp = ui
                        .interact(star_rect, ui.id().with("star"), Sense::click())
                        .on_hover_text("Bookmark this page")
                        .on_hover_cursor(CursorIcon::PointingHand);
                    draw_star(
                        ui.painter(),
                        star_rect.center(),
                        8.0,
                        starred,
                        if starred { GOLD } else { MUTED },
                    );
                    if star_resp.clicked() {
                        self.data.toggle_bookmark(&active_url, &active_title);
                    }

                    for (label, w, url) in [
                        ("History", 62.0, "hydrogen://history"),
                        ("Bookmarks", 86.0, "hydrogen://bookmarks"),
                        ("Passwords", 84.0, "hydrogen://passwords"),
                    ] {
                        let b = egui::Button::new(RichText::new(label).size(12.5).color(TEXT))
                            .fill(Color32::from_rgb(24, 33, 50))
                            .stroke(Stroke::new(1.0, Color32::from_rgb(44, 56, 80)))
                            .corner_radius(8.0);
                        if ui.add_sized([w, 30.0], b).clicked() {
                            *nav_target = Some((url.to_string(), true));
                        }
                    }

                    let tab = &self.tabs[self.active_tab];
                    let status = if tab.loading {
                        "...".to_string()
                    } else {
                        format!("{}ms", tab.elapsed_ms)
                    };
                    ui.label(RichText::new(status).size(12.5).color(ACCENT));
                });
            });
    }

    pub(crate) fn render_home_page(
        &mut self,
        ui: &mut egui::Ui,
        nav_target: &mut Option<(String, bool)>,
    ) {
        let tiles = [
            Tile { name: "Hacker News", domain: "news.ycombinator.com", url: "https://news.ycombinator.com", letter: "Y", bg: Color32::from_rgb(255, 102, 0), fg: Color32::WHITE, round: false },
            Tile { name: "Wikipedia", domain: "wikipedia.org", url: "https://en.wikipedia.org", letter: "W", bg: Color32::from_rgb(240, 240, 240), fg: Color32::from_rgb(20, 20, 20), round: false },
            Tile { name: "GitHub", domain: "github.com", url: "https://github.com", letter: "G", bg: Color32::from_rgb(235, 238, 242), fg: Color32::from_rgb(20, 24, 30), round: true },
            Tile { name: "Rust Docs", domain: "doc.rust-lang.org", url: "https://doc.rust-lang.org/std/", letter: "R", bg: Color32::from_rgb(196, 98, 58), fg: Color32::WHITE, round: true },
            Tile { name: "DuckDuckGo", domain: "duckduckgo.com", url: "https://lite.duckduckgo.com/lite/", letter: "D", bg: Color32::from_rgb(222, 88, 51), fg: Color32::WHITE, round: true },
            Tile { name: "Lobsters", domain: "lobste.rs", url: "https://lobste.rs", letter: "L", bg: Color32::from_rgb(140, 22, 22), fg: Color32::WHITE, round: false },
        ];

        egui::ScrollArea::vertical()
            .auto_shrink([false, false])
            .show(ui, |ui| {
                let w = ui.available_width().min(560.0);
                ui.vertical_centered(|ui| {
                    ui.allocate_ui_with_layout(
                        vec2(w, ui.available_height()),
                        egui::Layout::top_down(Align::Min),
                        |ui| {
                            ui.add_space(70.0);
                            ui.vertical_centered(|ui| {
                                ui.label(RichText::new("Hydrogen").size(19.0).color(TEXT));
                            });
                            ui.add_space(14.0);

                            let (rect, _) = ui.allocate_exact_size(vec2(w, 42.0), Sense::hover());
                            ui.painter().rect_filled(rect, 11.0, BORDER);
                            ui.painter().rect_filled(rect.shrink(1.0), 10.0, FIELD);
                            draw_search(ui.painter(), pos2(rect.left() + 24.0, rect.center().y), MUTED);
                            let text_rect = Rect::from_min_max(
                                pos2(rect.left() + 46.0, rect.top() + 2.0),
                                pos2(rect.right() - 12.0, rect.bottom() - 2.0),
                            );
                            let edit = ui.put(
                                text_rect,
                                egui::TextEdit::singleline(&mut self.home_search)
                                    .frame(false)
                                    .font(FontId::proportional(15.0))
                                    .vertical_align(Align::Center)
                                    .desired_width(text_rect.width())
                                    .hint_text(
                                        RichText::new("Search the web or type any URL...")
                                            .color(MUTED),
                                    ),
                            );
                            if edit.lost_focus() && ui.input(|i| i.key_pressed(egui::Key::Enter)) {
                                let q = self.home_search.trim().to_string();
                                if !q.is_empty() {
                                    *nav_target = Some((q, true));
                                    self.home_search.clear();
                                }
                            }

                            ui.add_space(26.0);
                            ui.label(RichText::new("Quick Launch").size(13.5).color(SUBTLE));
                            ui.add_space(6.0);

                            let gap = 10.0;
                            let cw = (w - 2.0 * gap) / 3.0;
                            ui.spacing_mut().item_spacing.y = gap;
                            for row in tiles.chunks(3) {
                                ui.horizontal(|ui| {
                                    ui.spacing_mut().item_spacing.x = gap;
                                    for t in row {
                                        if tile(ui, cw, t) {
                                            *nav_target = Some((t.url.to_string(), true));
                                        }
                                    }
                                });
                            }

                            ui.add_space(22.0);
                            ui.columns(2, |cols| {
                                cols[0].label(RichText::new("Bookmarks").size(13.5).color(SUBTLE));
                                cols[0].add_space(4.0);
                                if self.data.bookmarks.is_empty() {
                                    cols[0].label(
                                        RichText::new("Click the star in the address bar to save sites.")
                                            .size(12.0)
                                            .color(MUTED),
                                    );
                                } else {
                                    for bm in self.data.bookmarks.iter().take(6) {
                                        let r = cols[0]
                                            .add(
                                                egui::Label::new(
                                                    RichText::new(truncate(&bm.title, 34))
                                                        .size(12.5)
                                                        .color(MUTED),
                                                )
                                                .sense(Sense::click()),
                                            )
                                            .on_hover_cursor(CursorIcon::PointingHand)
                                            .on_hover_text(&bm.url);
                                        if r.clicked() {
                                            *nav_target = Some((bm.url.clone(), true));
                                        }
                                    }
                                }

                                cols[1].label(RichText::new("Recent History").size(13.5).color(SUBTLE));
                                cols[1].add_space(4.0);
                                if self.data.history.is_empty() {
                                    cols[1].label(
                                        RichText::new("Visited pages will appear here.")
                                            .size(12.0)
                                            .color(MUTED),
                                    );
                                } else {
                                    for item in self.data.history.iter().take(6) {
                                        let r = cols[1]
                                            .add(
                                                egui::Label::new(
                                                    RichText::new(truncate(&item.title, 34))
                                                        .size(12.5)
                                                        .color(MUTED),
                                                )
                                                .sense(Sense::click()),
                                            )
                                            .on_hover_cursor(CursorIcon::PointingHand)
                                            .on_hover_text(&item.url);
                                        if r.clicked() {
                                            *nav_target = Some((item.url.clone(), true));
                                        }
                                    }
                                }
                            });
                        },
                    );
                });
            });
    }
}
