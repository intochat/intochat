use serde_json::{json, Value};

#[link(wasm_import_module = "figcraft")]
extern "C" {
    fn call(cmd_ptr: *const u8, cmd_len: i32, params_ptr: *const u8, params_len: i32) -> i32;
    fn reply_len() -> i32;
    fn reply_read(ptr: *mut u8, len: i32) -> i32;
    fn log(ptr: *const u8, len: i32);
    fn notify(ptr: *const u8, len: i32);
    fn set_output(ptr: *const u8, len: i32);
}

fn read_reply() -> String {
    unsafe {
        let len = reply_len();
        if len <= 0 {
            return String::new();
        }
        let mut buf = vec![0u8; len as usize];
        let copied = reply_read(buf.as_mut_ptr(), len);
        buf.truncate(copied.max(0) as usize);
        String::from_utf8_lossy(&buf).into_owned()
    }
}

fn fc_call(cmd: &str, params: &Value) -> Result<Value, String> {
    let p_str = params.to_string();
    let status = unsafe {
        call(
            cmd.as_ptr(),
            cmd.len() as i32,
            p_str.as_ptr(),
            p_str.len() as i32,
        )
    };
    let reply = read_reply();
    if status == 0 {
        serde_json::from_str(&reply).map_err(|e| format!("JSON parse error for {cmd}: {e}"))
    } else {
        Err(format!("{cmd} failed: {reply}"))
    }
}

fn fc_log(msg: &str) {
    unsafe { log(msg.as_ptr(), msg.len() as i32) };
}

fn fc_notify(msg: &str) {
    unsafe { notify(msg.as_ptr(), msg.len() as i32) };
}

fn fc_output(val: &Value) {
    let s = val.to_string();
    unsafe { set_output(s.as_ptr(), s.len() as i32) };
}

fn parse_hex_rgb(hex: &str) -> Option<(f64, f64, f64)> {
    let h = hex.trim().trim_start_matches('#');
    if h.len() < 6 {
        return None;
    }
    let r = u8::from_str_radix(&h[0..2], 16).ok()? as f64 / 255.0;
    let g = u8::from_str_radix(&h[2..4], 16).ok()? as f64 / 255.0;
    let b = u8::from_str_radix(&h[4..6], 16).ok()? as f64 / 255.0;
    Some((r, g, b))
}

fn rel_luminance(r: f64, g: f64, b: f64) -> f64 {
    let lin = |c: f64| {
        if c <= 0.03928 {
            c / 12.92
        } else {
            ((c + 0.055) / 1.055).powf(2.4)
        }
    };
    0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
}

fn contrast_ratio(c1: (f64, f64, f64), c2: (f64, f64, f64)) -> f64 {
    let l1 = rel_luminance(c1.0, c1.1, c1.2);
    let l2 = rel_luminance(c2.0, c2.1, c2.2);
    let (hi, lo) = if l1 > l2 { (l1, l2) } else { (l2, l1) };
    (hi + 0.05) / (lo + 0.05)
}

fn extract_fill_rgb(node: &Value) -> Option<(f64, f64, f64)> {
    if let Some(fills) = node.get("fills").and_then(|v| v.as_array()) {
        for f in fills {
            if f.get("visible").and_then(|v| v.as_bool()) == Some(false) {
                continue;
            }
            if let Some(color) = f.get("color") {
                if let Some(s) = color.as_str() {
                    if let Some(rgb) = parse_hex_rgb(s) {
                        return Some(rgb);
                    }
                } else if let (Some(r), Some(g), Some(b)) = (
                    color.get("r").and_then(|v| v.as_f64()),
                    color.get("g").and_then(|v| v.as_f64()),
                    color.get("b").and_then(|v| v.as_f64()),
                ) {
                    return Some((r, g, b));
                }
            }
        }
    }
    None
}

fn is_banned_font(family: &str) -> bool {
    let lower = family.to_ascii_lowercase();
    lower.contains("jetbrains")
        || lower.contains("mono")
        || lower.contains("courier")
        || lower.contains("consolas")
        || lower.contains("menlo")
}

struct AuditStats {
    nodes_scanned: usize,
    text_nodes: usize,
    banned_fonts: Vec<Value>,
    clipped_text: Vec<Value>,
    contrast_issues: Vec<Value>,
}

fn walk_node(node: &Value, parent_bg: (f64, f64, f64), stats: &mut AuditStats) {
    stats.nodes_scanned += 1;
    let id = node.get("id").and_then(|v| v.as_i64()).unwrap_or(0);
    let name = node.get("name").and_then(|v| v.as_str()).unwrap_or("");
    let kind = node.get("type").and_then(|v| v.as_str()).unwrap_or("");
    let my_bg = extract_fill_rgb(node).unwrap_or(parent_bg);

    if kind.eq_ignore_ascii_case("text") {
        stats.text_nodes += 1;
        if let Some(family) = node
            .get("fontFamily")
            .or_else(|| node.get("font"))
            .and_then(|v| v.as_str())
        {
            if is_banned_font(family) {
                stats.banned_fonts.push(json!({"id": id, "name": name, "font": family}));
            }
        }
        let w = node.get("width").and_then(|v| v.as_f64()).unwrap_or(100.0);
        let h = node.get("height").and_then(|v| v.as_f64()).unwrap_or(20.0);
        if w < 4.0 || h < 4.0 {
            stats.clipped_text.push(json!({"id": id, "name": name, "width": w, "height": h}));
        }
        if let Some(fg) = extract_fill_rgb(node) {
            let ratio = contrast_ratio(fg, parent_bg);
            let size = node.get("fontSize").and_then(|v| v.as_f64()).unwrap_or(14.0);
            let min_ratio = if size >= 18.0 { 3.0 } else { 4.5 };
            if ratio < min_ratio {
                stats.contrast_issues.push(json!({
                    "id": id,
                    "name": name,
                    "ratio": (ratio * 100.0).round() / 100.0,
                    "required": min_ratio
                }));
            }
        }
    }

    if let Some(children) = node.get("children").and_then(|v| v.as_array()) {
        for ch in children {
            walk_node(ch, my_bg, stats);
        }
    }
}

fn scan_current_page() -> Result<AuditStats, String> {
    let pages = fc_call("page.list", &json!({}))?;
    let arr = pages
        .as_array()
        .or_else(|| pages.get("pages").and_then(|v| v.as_array()));
    let active_id = pages
        .get("current")
        .or_else(|| pages.get("active"))
        .and_then(|v| v.as_i64())
        .or_else(|| {
            arr.and_then(|list| {
                list.iter()
                    .find(|p| {
                        p.get("current").and_then(|c| c.as_bool()) == Some(true)
                            || p.get("active").and_then(|c| c.as_bool()) == Some(true)
                    })
                    .or_else(|| list.first())
            })
            .and_then(|p| p.get("id").and_then(|i| i.as_i64()))
        })
        .ok_or_else(|| "Could not determine active page id".to_string())?;

    let root = fc_call("node.get", &json!({"id": active_id}))?;
    let mut stats = AuditStats {
        nodes_scanned: 0,
        text_nodes: 0,
        banned_fonts: Vec::new(),
        clipped_text: Vec::new(),
        contrast_issues: Vec::new(),
    };
    walk_node(&root, (0.09, 0.08, 0.06), &mut stats);
    Ok(stats)
}

fn run_anatomy(selection: &[i64]) -> Result<Value, String> {
    let target_id = selection
        .first()
        .copied()
        .ok_or_else(|| "Select a frame or component to generate anatomy callouts".to_string())?;
    let node = fc_call("node.get", &json!({"id": target_id}))?;
    let name = node.get("name").and_then(|v| v.as_str()).unwrap_or("Component");
    let children = node
        .get("children")
        .and_then(|v| v.as_array())
        .cloned()
        .unwrap_or_default();

    let mut annotated = 0usize;
    for (idx, ch) in children.iter().take(12).enumerate() {
        if let Some(cid) = ch.get("id").and_then(|v| v.as_i64()) {
            let cname = ch.get("name").and_then(|v| v.as_str()).unwrap_or("Part");
            let label = format!("{}. {}", idx + 1, cname);
            let _ = fc_call(
                "annotation.add",
                &json!({
                    "id": cid,
                    "label": label,
                    "properties": ["width", "height", "fills", "cornerRadius"]
                }),
            );
            annotated += 1;
        }
    }

    Ok(json!({
        "component": name,
        "targetId": target_id,
        "annotatedParts": annotated
    }))
}

#[no_mangle]
pub extern "C" fn figcraft_run(_input_len: i32) -> i32 {
    let raw_input = read_reply();
    let input: Value = match serde_json::from_str(&raw_input) {
        Ok(v) => v,
        Err(e) => {
            fc_output(&json!({"error": format!("Invalid input JSON: {e}")}));
            return 1;
        }
    };

    let command = input
        .get("command")
        .and_then(|v| v.as_str())
        .unwrap_or("lint");
    let selection: Vec<i64> = input
        .get("selection")
        .and_then(|v| v.as_array())
        .map(|a| a.iter().filter_map(|x| x.as_i64()).collect())
        .unwrap_or_default();

    let result = match command {
        "lint" => scan_current_page().map(|s| {
            let violations = s.banned_fonts.len() + s.clipped_text.len();
            fc_log(&format!(
                "IntoChat Design Lint: {} nodes scanned, {} violations",
                s.nodes_scanned, violations
            ));
            json!({
                "command": "lint",
                "nodesScanned": s.nodes_scanned,
                "textNodes": s.text_nodes,
                "violations": violations,
                "bannedFonts": s.banned_fonts,
                "clippedText": s.clipped_text
            })
        }),
        "contrast" => scan_current_page().map(|s| {
            json!({
                "command": "contrast",
                "textNodes": s.text_nodes,
                "contrastIssuesCount": s.contrast_issues.len(),
                "issues": s.contrast_issues
            })
        }),
        "anatomy" => run_anatomy(&selection),
        "superfuture_review" => scan_current_page().map(|s| {
            let mut score: i32 = 100;
            score -= (s.banned_fonts.len() as i32 * 5).min(20);
            score -= (s.clipped_text.len() as i32 * 4).min(20);
            score -= (s.contrast_issues.len() as i32 * 2).min(15);
            let score = score.max(0);
            let report = json!({
                "command": "superfuture_review",
                "score": score,
                "passed": score >= 92,
                "nodesScanned": s.nodes_scanned,
                "textNodes": s.text_nodes,
                "bannedFonts": s.banned_fonts.len(),
                "clippedText": s.clipped_text.len(),
                "contrastIssues": s.contrast_issues.len()
            });
            let _ = fc_call(
                "document.setPluginData",
                &json!({"key": "last_superfuture_review", "value": report.to_string()}),
            );
            fc_notify(&format!("Superfuture Design Review: {}/100", score));
            report
        }),
        other => Err(format!("Unknown command: {other}")),
    };

    match result {
        Ok(val) => {
            fc_output(&val);
            0
        }
        Err(err) => {
            fc_output(&json!({"error": err}));
            1
        }
    }
}
