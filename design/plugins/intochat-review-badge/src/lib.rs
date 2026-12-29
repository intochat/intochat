use serde_json::{json, Value};

#[link(wasm_import_module = "figcraft")]
extern "C" {
    fn reply_len() -> i32;
    fn reply_read(ptr: *mut u8, len: i32) -> i32;
    fn set_output(ptr: *const u8, len: i32);
    fn widget_render(ptr: *const u8, len: i32) -> i32;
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

fn fc_output(val: &Value) {
    let s = val.to_string();
    unsafe { set_output(s.as_ptr(), s.len() as i32) };
}

#[no_mangle]
pub extern "C" fn figcraft_run(_input_len: i32) -> i32 {
    let raw = read_reply();
    let input: Value = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(e) => {
            fc_output(&json!({"error": format!("Invalid widget input: {e}")}));
            return 1;
        }
    };

    let mut status = input
        .pointer("/widget/state/status")
        .and_then(|v| v.as_str())
        .unwrap_or("Ready for Review")
        .to_string();
    let notes = input
        .pointer("/widget/state/notes")
        .and_then(|v| v.as_str())
        .unwrap_or("Pin comments on any frame; click status pill to cycle.")
        .to_string();

    if let Some(target) = input.pointer("/widget/event/target").and_then(|v| v.as_str()) {
        if target == "cycle_status" {
            status = match status.as_str() {
                "Draft" => "Ready for Review".to_string(),
                "Ready for Review" => "Approved for Dev".to_string(),
                _ => "Draft".to_string(),
            };
        }
    }

    let (badge_bg, badge_fg) = match status.as_str() {
        "Approved for Dev" => ("#E6F6EC", "#12A150"),
        "Ready for Review" => ("#E7EEFF", "#1644C7"),
        _ => ("#FDF3DC", "#B87A08"),
    };

    let desc = json!({
        "state": { "status": status, "notes": notes },
        "root": {
            "type": "frame",
            "name": "IntoChat Review Sign-Off",
            "layout": "vertical",
            "gap": 10,
            "padding": 16,
            "radius": 14,
            "width": 360,
            "fill": "#FFFFFF",
            "stroke": "#DFD9CD",
            "strokeWeight": 1,
            "children": [
                {
                    "type": "frame",
                    "layout": "horizontal",
                    "gap": 10,
                    "align": "center",
                    "children": [
                        {
                            "type": "text",
                            "text": "INTOCHAT V1.3 DESIGN REVIEW",
                            "size": 11,
                            "bold": true,
                            "color": "#6E675C"
                        },
                        {
                            "type": "frame",
                            "target": "cycle_status",
                            "layout": "horizontal",
                            "padding": 6,
                            "radius": 999,
                            "fill": badge_bg,
                            "children": [
                                {
                                    "type": "text",
                                    "text": status,
                                    "size": 12,
                                    "bold": true,
                                    "color": badge_fg
                                }
                            ]
                        }
                    ]
                },
                {
                    "type": "text",
                    "field": "notes",
                    "text": notes,
                    "size": 13,
                    "width": 328,
                    "color": "#3D3830"
                }
            ]
        }
    });

    let s = desc.to_string();
    let st = unsafe { widget_render(s.as_ptr(), s.len() as i32) };
    if st != 0 {
        let err = read_reply();
        fc_output(&json!({"error": format!("widget_render failed: {err}")}));
        return 1;
    }
    fc_output(&json!({"status": status}));
    0
}
