use std::ffi::c_char;

use crate::iroh_node::{BLOB_FETCH_ALPN, IcNetNode, parse_target_addr};
use crate::{copy_bytes_to_out, read_c_str};

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_blob_put(
    node: *const IcNetNode,
    data: *const u8,
    data_len: i32,
    out_hash_hex: *mut u8,
    out_cap: i32,
) -> i32 {
    if node.is_null() || data.is_null() || data_len < 0 {
        return -1;
    }
    let node = unsafe { &*node };
    let bytes = unsafe { std::slice::from_raw_parts(data, data_len as usize) }.to_vec();
    let hash_hex = blake3::hash(&bytes).to_hex().to_string();

    if let Ok(mut map) = node.raw_blobs.lock() {
        map.insert(hash_hex.clone(), bytes.clone());
    }
    let store = node.blob_store.clone();
    node.runtime.block_on(async move {
        let _ = store.add_slice(bytes).await;
    });

    copy_bytes_to_out(hash_hex.as_bytes(), out_hash_hex, out_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_blob_fetch(
    node: *const IcNetNode,
    provider_addr: *const c_char,
    hash_hex: *const c_char,
    out_buf: *mut u8,
    out_cap: i32,
) -> i32 {
    if node.is_null() || provider_addr.is_null() || hash_hex.is_null() {
        return -1;
    }
    let node = unsafe { &*node };
    let provider_str = read_c_str(provider_addr);
    let expected_hash = read_c_str(hash_hex).trim().to_lowercase();
    if expected_hash.len() != 64 {
        return -2;
    }
    let Ok((addr, _)) = parse_target_addr(&provider_str) else {
        return -3;
    };

    let fetched: Result<Vec<u8>, String> = node.runtime.block_on(async move {
        let conn = tokio::time::timeout(
            std::time::Duration::from_secs(5),
            node.router.endpoint().connect(addr, BLOB_FETCH_ALPN),
        )
        .await
        .map_err(|_| "blob connect timeout".to_string())?
        .map_err(|e| format!("blob connect failed: {e}"))?;

        let (mut send, mut recv) = conn
            .open_bi()
            .await
            .map_err(|e| format!("open_bi failed: {e}"))?;
        send.write_all(expected_hash.as_bytes())
            .await
            .map_err(|e| format!("write hash failed: {e}"))?;
        send.finish().map_err(|e| format!("finish failed: {e}"))?;

        let mut len_buf = [0u8; 4];
        recv.read_exact(&mut len_buf)
            .await
            .map_err(|e| format!("read len failed: {e}"))?;
        let len = u32::from_be_bytes(len_buf) as usize;
        if len == 0 {
            return Err("blob not found".to_string());
        }
        let mut data = vec![0u8; len];
        recv.read_exact(&mut data)
            .await
            .map_err(|e| format!("read blob failed: {e}"))?;
        conn.close(0u32.into(), b"done");

        let actual_hash = blake3::hash(&data).to_hex().to_string();
        if actual_hash != expected_hash {
            return Err("blake3 mismatch".to_string());
        }
        Ok(data)
    });

    match fetched {
        Ok(bytes) => copy_bytes_to_out(&bytes, out_buf, out_cap),
        Err(_) => -4,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::iroh_node::{ic_net_node_bound_addr, ic_net_node_start, ic_net_node_stop};
    use std::ffi::CString;

    #[test]
    fn two_iroh_nodes_transfer_blake3_verified_blob() {
        let seed_a =
            CString::new("3333333333333333333333333333333333333333333333333333333333333333")
                .unwrap();
        let seed_b =
            CString::new("4444444444444444444444444444444444444444444444444444444444444444")
                .unwrap();
        let relay = CString::new("loopback").unwrap();

        let node_a = ic_net_node_start(seed_a.as_ptr(), relay.as_ptr());
        let node_b = ic_net_node_start(seed_b.as_ptr(), relay.as_ptr());
        assert!(!node_a.is_null() && !node_b.is_null());

        let blob_data = b"verified-gguf-shard-payload-2026";
        let mut hash_buf = [0u8; 64];
        let hash_len = ic_net_blob_put(
            node_a,
            blob_data.as_ptr(),
            blob_data.len() as i32,
            hash_buf.as_mut_ptr(),
            hash_buf.len() as i32,
        );
        assert_eq!(hash_len, 64);
        let hash_c = CString::new(&hash_buf[..64]).unwrap();

        let mut addr_buf = [0u8; 256];
        let addr_len = ic_net_node_bound_addr(node_a, addr_buf.as_mut_ptr(), addr_buf.len() as i32);
        let addr_c = CString::new(&addr_buf[..addr_len as usize]).unwrap();

        let mut out_buf = [0u8; 256];
        let fetched_len = ic_net_blob_fetch(
            node_b,
            addr_c.as_ptr(),
            hash_c.as_ptr(),
            out_buf.as_mut_ptr(),
            out_buf.len() as i32,
        );
        assert_eq!(fetched_len, blob_data.len() as i32);
        assert_eq!(&out_buf[..fetched_len as usize], blob_data);

        ic_net_node_stop(node_a);
        ic_net_node_stop(node_b);
    }
}
