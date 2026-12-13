//! Pure-Rust HTML5 DOM parser and flat layout/render-tree builder powered by Servo's `html5ever`.
//! Also detects login/password forms so Hydrogen can offer quick password saving.

use scraper::{ElementRef, Html, Node};
use url::Url;

#[derive(Debug, Clone)]
pub struct TextSpan {
    pub text: String,
    pub href: Option<String>,
    pub bold: bool,
    pub italic: bool,
    pub code: bool,
}

#[derive(Debug, Clone)]
pub enum RenderNode {
    Heading {
        level: u8,
        text: String,
    },
    Paragraph {
        spans: Vec<TextSpan>,
    },
    ListItem {
        ordered: bool,
        index: usize,
        spans: Vec<TextSpan>,
    },
    CodeBlock {
        text: String,
    },
    Blockquote {
        text: String,
    },
    Table {
        rows: Vec<Vec<String>>,
    },
    ImageAlt {
        alt: String,
        src: String,
    },
    Divider,
}

pub struct ParsedPage {
    pub title: String,
    pub nodes: Vec<RenderNode>,
    pub has_login_form: bool,
}

pub fn parse_html_document(html: &str, base_url: &Url) -> ParsedPage {
    let doc = Html::parse_document(html);

    let title = doc
        .select(&scraper::Selector::parse("title").unwrap())
        .next()
        .map(|el| normalize_ws(&el.text().collect::<String>()))
        .filter(|t| !t.is_empty())
        .unwrap_or_else(|| base_url.host_str().unwrap_or("Page").to_string());

    let has_login_form = doc
        .select(&scraper::Selector::parse("input[type=\"password\"]").unwrap())
        .next()
        .is_some();

    let mut nodes = Vec::with_capacity(128);
    if let Some(body) = doc
        .select(&scraper::Selector::parse("body").unwrap())
        .next()
    {
        walk_block(body, base_url, &mut nodes);
    } else {
        walk_block(doc.root_element(), base_url, &mut nodes);
    }

    ParsedPage {
        title,
        nodes,
        has_login_form,
    }
}

fn walk_block(el: ElementRef<'_>, base: &Url, out: &mut Vec<RenderNode>) {
    for child in el.children() {
        let Some(child_el) = ElementRef::wrap(child) else {
            continue;
        };
        let tag = child_el.value().name();
        match tag {
            "script" | "style" | "svg" | "template" | "head" => continue,
            "h1" | "h2" | "h3" | "h4" | "h5" | "h6" => {
                let level = tag.as_bytes()[1] - b'0';
                let text = normalize_ws(&child_el.text().collect::<String>());
                if has_link(child_el) {
                    // Keep headline links clickable.
                    let spans = collect_spans(child_el, base, true, false, false, None);
                    if !spans.is_empty() {
                        out.push(RenderNode::Paragraph { spans });
                    }
                } else if !text.is_empty() {
                    out.push(RenderNode::Heading { level, text });
                }
            }
            "p" => {
                let spans = collect_spans(child_el, base, false, false, false, None);
                if !spans.is_empty() {
                    out.push(RenderNode::Paragraph { spans });
                }
            }
            "pre" => {
                let text = child_el.text().collect::<String>();
                if !text.trim().is_empty() {
                    out.push(RenderNode::CodeBlock {
                        text: text.trim_end().to_string(),
                    });
                }
            }
            "blockquote" => {
                let text = normalize_ws(&child_el.text().collect::<String>());
                if !text.is_empty() {
                    out.push(RenderNode::Blockquote { text });
                }
            }
            "ul" | "ol" => {
                let ordered = tag == "ol";
                let mut idx = 1usize;
                for li in child_el.children().filter_map(ElementRef::wrap) {
                    if li.value().name() == "li" {
                        let spans = collect_spans(li, base, false, false, false, None);
                        if !spans.is_empty() {
                            out.push(RenderNode::ListItem {
                                ordered,
                                index: idx,
                                spans,
                            });
                            idx += 1;
                        }
                    } else {
                        walk_block(li, base, out);
                    }
                }
            }
            "table" if has_link(child_el) => push_link_rows(child_el, base, out),
            "table" => {
                let rows = extract_table(child_el);
                if !rows.is_empty() {
                    out.push(RenderNode::Table { rows });
                }
            }
            "hr" => out.push(RenderNode::Divider),
            "img" => {
                let alt = child_el
                    .value()
                    .attr("alt")
                    .unwrap_or("")
                    .trim()
                    .to_string();
                let src = child_el
                    .value()
                    .attr("src")
                    .and_then(|s| base.join(s).ok())
                    .map(|u| u.to_string())
                    .unwrap_or_default();
                if !alt.is_empty() || !src.is_empty() {
                    out.push(RenderNode::ImageAlt { alt, src });
                }
            }
            "a" => {
                let href = child_el.value().attr("href").and_then(|h| resolve_link(base, h));
                let spans = collect_spans(child_el, base, false, false, false, href);
                if !spans.is_empty() {
                    out.push(RenderNode::Paragraph { spans });
                }
            }
            _ => {
                if has_block_children(child_el) {
                    walk_block(child_el, base, out);
                } else {
                    let spans = collect_spans(child_el, base, false, false, false, None);
                    if !spans.is_empty() {
                        out.push(RenderNode::Paragraph { spans });
                    }
                }
            }
        }
    }
}

fn has_link(el: ElementRef<'_>) -> bool {
    el.select(&scraper::Selector::parse("a[href]").unwrap())
        .next()
        .is_some()
}

/// Resolve a link against the page URL, skipping DuckDuckGo's redirect wrapper.
fn resolve_link(base: &Url, href: &str) -> Option<String> {
    let url = base.join(href).ok()?;
    let is_ddg = url.host_str().is_some_and(|h| h.ends_with("duckduckgo.com"));
    if is_ddg && url.path() == "/l/" {
        if let Some((_, target)) = url.query_pairs().find(|(k, _)| k == "uddg") {
            return Some(target.into_owned());
        }
    }
    Some(url.to_string())
}

/// Tables that contain links (search results, link lists) become one line per
/// row so the links stay clickable.
fn push_link_rows(table: ElementRef<'_>, base: &Url, out: &mut Vec<RenderNode>) {
    let tr_sel = scraper::Selector::parse("tr").unwrap();
    let cell_sel = scraper::Selector::parse("th, td").unwrap();
    let nested_sel = scraper::Selector::parse("table").unwrap();
    for tr in table.select(&tr_sel).take(500) {
        // Rows that only wrap another table are covered by the inner rows.
        if tr.select(&nested_sel).next().is_some() {
            continue;
        }
        let mut spans: Vec<TextSpan> = Vec::new();
        for cell in tr.select(&cell_sel) {
            let part = collect_spans(cell, base, false, false, false, None);
            if part.is_empty() {
                continue;
            }
            if !spans.is_empty() {
                spans.push(TextSpan {
                    text: " ".to_string(),
                    href: None,
                    bold: false,
                    italic: false,
                    code: false,
                });
            }
            spans.extend(part);
        }
        if !spans.is_empty() {
            out.push(RenderNode::Paragraph { spans });
        }
    }
}

fn has_block_children(el: ElementRef<'_>) -> bool {
    el.children().filter_map(ElementRef::wrap).any(|c| {
        matches!(
            c.value().name(),
            "div"
                | "section"
                | "article"
                | "main"
                | "header"
                | "footer"
                | "nav"
                | "aside"
                | "p"
                | "h1"
                | "h2"
                | "h3"
                | "h4"
                | "h5"
                | "h6"
                | "ul"
                | "ol"
                | "table"
                | "pre"
                | "blockquote"
                | "form"
                | "noscript"
        )
    })
}

fn collect_spans(
    el: ElementRef<'_>,
    base: &Url,
    bold: bool,
    italic: bool,
    code: bool,
    href: Option<String>,
) -> Vec<TextSpan> {
    let mut spans = Vec::new();
    for child in el.children() {
        match child.value() {
            Node::Text(t) => {
                let text = normalize_ws_keep_edges(t);
                if !text.is_empty() && text != " " {
                    spans.push(TextSpan {
                        text,
                        href: href.clone(),
                        bold,
                        italic,
                        code,
                    });
                }
            }
            Node::Element(elem) => {
                let Some(child_el) = ElementRef::wrap(child) else {
                    continue;
                };
                match elem.name() {
                    "script" | "style" | "svg" => continue,
                    "br" => spans.push(TextSpan {
                        text: "\n".to_string(),
                        href: None,
                        bold: false,
                        italic: false,
                        code: false,
                    }),
                    "a" => {
                        let resolved = elem.attr("href").and_then(|h| resolve_link(base, h));
                        spans.extend(collect_spans(
                            child_el,
                            base,
                            bold,
                            italic,
                            code,
                            resolved.or_else(|| href.clone()),
                        ));
                    }
                    "b" | "strong" => {
                        spans.extend(collect_spans(
                            child_el,
                            base,
                            true,
                            italic,
                            code,
                            href.clone(),
                        ));
                    }
                    "i" | "em" => {
                        spans.extend(collect_spans(
                            child_el,
                            base,
                            bold,
                            true,
                            code,
                            href.clone(),
                        ));
                    }
                    "code" | "kbd" | "samp" => {
                        spans.extend(collect_spans(
                            child_el,
                            base,
                            bold,
                            italic,
                            true,
                            href.clone(),
                        ));
                    }
                    _ => {
                        spans.extend(collect_spans(
                            child_el,
                            base,
                            bold,
                            italic,
                            code,
                            href.clone(),
                        ));
                    }
                }
            }
            _ => {}
        }
    }
    spans
}

fn extract_table(table: ElementRef<'_>) -> Vec<Vec<String>> {
    let tr_sel = scraper::Selector::parse("tr").unwrap();
    let cell_sel = scraper::Selector::parse("th, td").unwrap();
    let mut rows = Vec::new();
    for tr in table.select(&tr_sel).take(60) {
        let cells: Vec<String> = tr
            .select(&cell_sel)
            .map(|c| normalize_ws(&c.text().collect::<String>()))
            .collect();
        if cells.iter().any(|c| !c.is_empty()) {
            rows.push(cells);
        }
    }
    rows
}

fn normalize_ws(s: &str) -> String {
    s.split_whitespace().collect::<Vec<_>>().join(" ")
}

fn normalize_ws_keep_edges(s: &str) -> String {
    let had_leading = s.chars().next().is_some_and(|c| c.is_whitespace());
    let had_trailing = s.chars().last().is_some_and(|c| c.is_whitespace());
    let core = normalize_ws(s);
    if core.is_empty() {
        return if had_leading || had_trailing {
            " ".to_string()
        } else {
            String::new()
        };
    }
    let mut out = String::with_capacity(core.len() + 2);
    if had_leading {
        out.push(' ');
    }
    out.push_str(&core);
    if had_trailing {
        out.push(' ');
    }
    out
}
