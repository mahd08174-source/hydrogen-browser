//! Pure-Rust async HTTP/2 + rustls networking engine with connection pooling
//! and Brotli/Gzip/Deflate decompression. Allows every website with zero URL blocking.

use std::{
    sync::mpsc::Sender,
    time::{Duration, Instant},
};

use reqwest::{
    header::{HeaderMap, HeaderValue, ACCEPT, ACCEPT_LANGUAGE},
    redirect::Policy,
    Client,
};
use tokio::runtime::Runtime;
use url::Url;

use crate::engine::{self, RenderNode};

pub struct FetchResponse {
    pub tab_id: u64,
    pub final_url: String,
    pub title: String,
    pub nodes: Vec<RenderNode>,
    pub has_login_form: bool,
    pub elapsed_ms: u128,
    pub bytes: usize,
    pub error: Option<String>,
}

pub struct NetEngine {
    runtime: Runtime,
    client: Client,
    tx: Sender<FetchResponse>,
}

impl NetEngine {
    pub fn new(tx: Sender<FetchResponse>) -> Self {
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .worker_threads(4)
            .enable_all()
            .build()
            .expect("failed to start tokio runtime");

        let mut headers = HeaderMap::new();
        headers.insert(
            ACCEPT,
            HeaderValue::from_static(
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            ),
        );
        headers.insert(ACCEPT_LANGUAGE, HeaderValue::from_static("en-US,en;q=0.9"));

        let client = Client::builder()
            .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Hydrogen/0.2 (Pure-Rust)")
            .default_headers(headers)
            .redirect(Policy::limited(10))
            .pool_max_idle_per_host(8)
            .tcp_nodelay(true)
            .timeout(Duration::from_secs(20))
            .build()
            .expect("failed to build reqwest client");

        Self {
            runtime,
            client,
            tx,
        }
    }

    pub fn fetch(&self, tab_id: u64, raw_url: String, ctx: egui::Context) {
        let client = self.client.clone();
        let tx = self.tx.clone();

        self.runtime.spawn(async move {
            let start = Instant::now();
            let result = fetch_inner(&client, &raw_url).await;
            let elapsed_ms = start.elapsed().as_millis();

            let msg = match result {
                Ok((final_url, bytes, parsed)) => FetchResponse {
                    tab_id,
                    final_url,
                    title: parsed.title,
                    nodes: parsed.nodes,
                    has_login_form: parsed.has_login_form,
                    elapsed_ms,
                    bytes,
                    error: None,
                },
                Err(err) => FetchResponse {
                    tab_id,
                    final_url: raw_url,
                    title: "Load Error".to_string(),
                    nodes: Vec::new(),
                    has_login_form: false,
                    elapsed_ms,
                    bytes: 0,
                    error: Some(err),
                },
            };

            let _ = tx.send(msg);
            ctx.request_repaint();
        });
    }
}

async fn fetch_inner(
    client: &Client,
    raw_url: &str,
) -> Result<(String, usize, engine::ParsedPage), String> {
    let resp = client
        .get(raw_url)
        .send()
        .await
        .map_err(|e| format!("Network error: {e}"))?;

    let status = resp.status();
    let final_url = resp.url().to_string();
    let base = Url::parse(&final_url).map_err(|e| format!("Invalid URL: {e}"))?;

    let content_type = resp
        .headers()
        .get(reqwest::header::CONTENT_TYPE)
        .and_then(|v| v.to_str().ok())
        .unwrap_or("text/html")
        .to_lowercase();

    let body_bytes = resp
        .bytes()
        .await
        .map_err(|e| format!("Read error: {e}"))?;
    let byte_len = body_bytes.len();

    let text = String::from_utf8_lossy(&body_bytes).into_owned();
    if content_type.contains("text/plain") || content_type.contains("application/json") {
        let parsed = engine::ParsedPage {
            title: format!("{} ({})", final_url, status.as_u16()),
            nodes: vec![RenderNode::CodeBlock { text }],
            has_login_form: false,
        };
        return Ok((final_url, byte_len, parsed));
    }

    let mut parsed = engine::parse_html_document(&text, &base);
    if !status.is_success() && parsed.nodes.is_empty() {
        parsed.nodes.push(RenderNode::Heading {
            level: 2,
            text: format!("HTTP {} — {}", status, final_url),
        });
    }
    Ok((final_url, byte_len, parsed))
}
