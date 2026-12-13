//! Persistent local storage for Hydrogen Browser:
//! browsing history, bookmarks, and saved passwords stored in `%APPDATA%\HydrogenBrowser\`.

use std::{
    fs,
    path::PathBuf,
    time::{SystemTime, UNIX_EPOCH},
};

use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HistoryEntry {
    pub url: String,
    pub title: String,
    pub visited_unix: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct BookmarkEntry {
    pub url: String,
    pub title: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct PasswordEntry {
    pub site: String,
    pub username: String,
    pub password: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct BrowserData {
    pub history: Vec<HistoryEntry>,
    pub bookmarks: Vec<BookmarkEntry>,
    pub passwords: Vec<PasswordEntry>,
}

fn data_dir() -> PathBuf {
    let base = std::env::var_os("APPDATA")
        .or_else(|| std::env::var_os("HOME"))
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("."));
    base.join("HydrogenBrowser")
}

fn data_file() -> PathBuf {
    data_dir().join("profile.json")
}

pub fn now_unix() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

pub fn format_relative_time(unix_ts: u64) -> String {
    let now = now_unix();
    let diff = now.saturating_sub(unix_ts);
    if diff < 60 {
        "Just now".to_string()
    } else if diff < 3600 {
        format!("{}m ago", diff / 60)
    } else if diff < 86_400 {
        format!("{}h ago", diff / 3600)
    } else {
        format!("{}d ago", diff / 86_400)
    }
}

impl BrowserData {
    pub fn load() -> Self {
        let path = data_file();
        let Ok(raw) = fs::read_to_string(&path) else {
            return Self::default();
        };
        serde_json::from_str(&raw).unwrap_or_default()
    }

    pub fn save(&self) {
        let dir = data_dir();
        if fs::create_dir_all(&dir).is_ok() {
            if let Ok(json) = serde_json::to_string_pretty(self) {
                let _ = fs::write(data_file(), json);
            }
        }
    }

    pub fn record_visit(&mut self, url: &str, title: &str) {
        if url.starts_with("hydrogen://") || url.is_empty() {
            return;
        }
        // Avoid consecutive duplicate entries for the same URL.
        if let Some(first) = self.history.first_mut() {
            if first.url == url {
                first.title = title.to_string();
                first.visited_unix = now_unix();
                self.save();
                return;
            }
        }
        self.history.insert(
            0,
            HistoryEntry {
                url: url.to_string(),
                title: title.to_string(),
                visited_unix: now_unix(),
            },
        );
        if self.history.len() > 500 {
            self.history.truncate(500);
        }
        self.save();
    }

    pub fn is_bookmarked(&self, url: &str) -> bool {
        self.bookmarks.iter().any(|b| b.url == url)
    }

    pub fn toggle_bookmark(&mut self, url: &str, title: &str) {
        if url.starts_with("hydrogen://") || url.is_empty() {
            return;
        }
        if let Some(pos) = self.bookmarks.iter().position(|b| b.url == url) {
            self.bookmarks.remove(pos);
        } else {
            self.bookmarks.insert(
                0,
                BookmarkEntry {
                    url: url.to_string(),
                    title: title.to_string(),
                },
            );
        }
        self.save();
    }

    pub fn add_password(&mut self, site: String, username: String, password: String) {
        if site.trim().is_empty() || username.trim().is_empty() || password.is_empty() {
            return;
        }
        if let Some(existing) = self
            .passwords
            .iter_mut()
            .find(|p| p.site.eq_ignore_ascii_case(&site) && p.username == username)
        {
            existing.password = password;
        } else {
            self.passwords.insert(
                0,
                PasswordEntry {
                    site,
                    username,
                    password,
                },
            );
        }
        self.save();
    }

    pub fn delete_password(&mut self, index: usize) {
        if index < self.passwords.len() {
            self.passwords.remove(index);
            self.save();
        }
    }
}
