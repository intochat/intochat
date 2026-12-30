use std::collections::{HashMap, VecDeque};
use std::ffi::c_char;
use std::net::{IpAddr, SocketAddr};
use std::str::FromStr;
use std::sync::{Arc, Mutex};
use std::time::Instant;

use iroh::{
    Endpoint, EndpointAddr, EndpointId, RelayMode, SecretKey, TransportAddr,
    endpoint::{Connection, presets},
    protocol::{AcceptError, ProtocolHandler, Router},
};
use iroh_blobs::{BlobsProtocol, store::mem::MemStore};
use tokio::runtime::Runtime;

use crate::{copy_bytes_to_out, read_c_str};

pub const ENVELOPE_ALPN: &[u8] = b"intochat/envelope/1";
pub const BLOB_FETCH_ALPN: &[u8] = b"intochat/blob/1";

pub struct IcNetNode {
    pub runtime: Runtime,
    pub router: Router,
    pub blob_store: MemStore,
    pub raw_blobs: Arc<Mutex<HashMap<String, Vec<u8>>>>,
    pub inbox: Arc<Mutex<VecDeque<Vec<u8>>>>,
}

#[derive(Debug, Clone)]
struct EnvelopeHandler {
    inbox: Arc<Mutex<VecDeque<Vec<u8>>>>,
}

impl ProtocolHandler for EnvelopeHandler {
    async fn accept(&self, connection: Connection) -> Result<(), AcceptError> {
        let (mut send, mut recv) = connection.accept_bi().await?;
        let mut len_buf = [0u8; 4];
        if recv.read_exact(&mut len_buf).await.is_err() {
            return Ok(());
        }
        let len = u32::from_be_bytes(len_buf) as usize;
        if len > 16 * 1024 * 1024 {
            return Ok(());
        }
        let mut payload = vec![0u8; len];
        if recv.read_exact(&mut payload).await.is_err() {
            return Ok(());
        }
        if let Ok(mut q) = self.inbox.lock() {
            if q.len() >= 1024 {
                q.pop_front();
            }
            q.push_back(payload);
        }
        let ack = b"OK";
        let _ = send.write_all(&(ack.len() as u32).to_be_bytes()).await;
        let _ = send.write_all(ack).await;
        let _ = send.finish();
        connection.closed().await;
        Ok(())
    }
}

#[derive(Debug, Clone)]
struct BlobFetchHandler {
    raw_blobs: Arc<Mutex<HashMap<String, Vec<u8>>>>,
}

impl ProtocolHandler for BlobFetchHandler {
    async fn accept(&self, connection: Connection) -> Result<(), AcceptError> {
        let (mut send, mut recv) = connection.accept_bi().await?;
        let mut hash_buf = [0u8; 64];
        if recv.read_exact(&mut hash_buf).await.is_err() {
            return Ok(());
        }
        let hash_hex = String::from_utf8_lossy(&hash_buf).to_string();
        let data = self
            .raw_blobs
            .lock()
            .ok()
            .and_then(|m| m.get(&hash_hex).cloned());
        match data {
            Some(bytes) => {
                let _ = send.write_all(&(bytes.len() as u32).to_be_bytes()).await;
                let _ = send.write_all(&bytes).await;
            }
            None => {
                let _ = send.write_all(&0u32.to_be_bytes()).await;
            }
        }
        let _ = send.finish();
        connection.closed().await;
        Ok(())
    }
}

pub(crate) fn parse_target_addr(raw: &str) -> Result<(EndpointAddr, i32), String> {
    let trimmed = raw.trim().strip_prefix("iroh://").unwrap_or(raw.trim());
    if let Some((id_part, addr_part)) = trimmed.split_once('@') {
        let endpoint_id =
            EndpointId::from_str(id_part.trim()).map_err(|e| format!("invalid EndpointId: {e}"))?;
        let sock: SocketAddr = addr_part
            .trim()
            .parse()
            .map_err(|e| format!("invalid socket addr: {e}"))?;
        let tier = if is_lan_ip(sock.ip()) { 1 } else { 2 };
        let addr = EndpointAddr::from_parts(endpoint_id, [TransportAddr::Ip(sock)]);
        Ok((addr, tier))
    } else {
        let endpoint_id =
            EndpointId::from_str(trimmed).map_err(|e| format!("invalid EndpointId: {e}"))?;
        Ok((EndpointAddr::new(endpoint_id), 3))
    }
}

fn is_lan_ip(ip: IpAddr) -> bool {
    match ip {
        IpAddr::V4(v4) => v4.is_loopback() || v4.is_private() || v4.is_link_local(),
        IpAddr::V6(v6) => v6.is_loopback(),
    }
}

fn parse_secret_key(seed_hex: &str) -> SecretKey {
    let trimmed = seed_hex.trim();
    if trimmed.len() == 64
        && let Ok(bytes) = hex::decode(trimmed)
        && bytes.len() == 32
    {
        let mut arr = [0u8; 32];
        arr.copy_from_slice(&bytes);
        return SecretKey::from_bytes(&arr);
    }
    let mut seed = [0u8; 32];
    let now_nanos = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_nanos())
        .unwrap_or(1);
    let hash = blake3::hash(&now_nanos.to_le_bytes());
    seed.copy_from_slice(hash.as_bytes());
    SecretKey::from_bytes(&seed)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_node_start(
    ed25519_seed_hex: *const c_char,
    relay_url: *const c_char,
) -> *mut IcNetNode {
    let seed_str = read_c_str(ed25519_seed_hex);
    let relay_str = read_c_str(relay_url);

    let Ok(runtime) = tokio::runtime::Builder::new_multi_thread()
        .worker_threads(2)
        .enable_all()
        .build()
    else {
        return std::ptr::null_mut();
    };

    let secret = parse_secret_key(&seed_str);
    let inbox = Arc::new(Mutex::new(VecDeque::new()));
    let raw_blobs = Arc::new(Mutex::new(HashMap::new()));

    let inbox_clone = inbox.clone();
    let raw_blobs_clone = raw_blobs.clone();

    let router_res: Result<(Router, MemStore), String> = runtime.block_on(async move {
        let blob_store = MemStore::new();
        let blobs_proto = BlobsProtocol::new(&blob_store, None);

        let mut builder = Endpoint::builder(presets::Minimal).secret_key(secret);
        if relay_str.is_empty()
            || relay_str.eq_ignore_ascii_case("disabled")
            || relay_str.eq_ignore_ascii_case("loopback")
        {
            builder = builder.relay_mode(RelayMode::Disabled);
        }
        let endpoint = builder
            .bind()
            .await
            .map_err(|e| format!("iroh bind failed: {e}"))?;

        let router = Router::builder(endpoint)
            .accept(ENVELOPE_ALPN, EnvelopeHandler { inbox: inbox_clone })
            .accept(
                BLOB_FETCH_ALPN,
                BlobFetchHandler {
                    raw_blobs: raw_blobs_clone,
                },
            )
            .accept(iroh_blobs::ALPN, blobs_proto)
            .spawn();
        Ok((router, blob_store))
    });

    match router_res {
        Ok((router, blob_store)) => Box::into_raw(Box::new(IcNetNode {
            runtime,
            router,
            blob_store,
            raw_blobs,
            inbox,
        })),
        Err(_) => std::ptr::null_mut(),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_node_id(node: *const IcNetNode, out_buf: *mut u8, out_cap: i32) -> i32 {
    if node.is_null() {
        return -1;
    }
    let node = unsafe { &*node };
    let id_str = node.router.endpoint().id().to_string();
    copy_bytes_to_out(id_str.as_bytes(), out_buf, out_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_node_bound_addr(
    node: *const IcNetNode,
    out_buf: *mut u8,
    out_cap: i32,
) -> i32 {
    if node.is_null() {
        return -1;
    }
    let node = unsafe { &*node };
    let id_str = node.router.endpoint().id().to_string();
    let sock_opt = node
        .router
        .endpoint()
        .bound_sockets()
        .into_iter()
        .find(|s| s.is_ipv4())
        .or_else(|| node.router.endpoint().bound_sockets().into_iter().next())
        .map(|s| {
            if s.ip().is_unspecified() {
                SocketAddr::new(IpAddr::V4(std::net::Ipv4Addr::LOCALHOST), s.port())
            } else {
                s
            }
        });
    let formatted = match sock_opt {
        Some(sock) => format!("{id_str}@{sock}"),
        None => id_str,
    };
    copy_bytes_to_out(formatted.as_bytes(), out_buf, out_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_send_envelope(
    node: *const IcNetNode,
    target_addr: *const c_char,
    payload: *const u8,
    payload_len: i32,
    out_response: *mut u8,
    response_cap: i32,
    out_response_len: *mut i32,
    out_rtt_us: *mut i64,
) -> i32 {
    if node.is_null() || target_addr.is_null() || payload.is_null() || payload_len < 0 {
        return -1;
    }
    let node = unsafe { &*node };
    let target_str = read_c_str(target_addr);
    let Ok((addr, tier)) = parse_target_addr(&target_str) else {
        return -2;
    };
    let bytes = unsafe { std::slice::from_raw_parts(payload, payload_len as usize) }.to_vec();

    let start = Instant::now();
    let result: Result<Vec<u8>, String> = node.runtime.block_on(async move {
        let conn = tokio::time::timeout(
            std::time::Duration::from_secs(5),
            node.router.endpoint().connect(addr, ENVELOPE_ALPN),
        )
        .await
        .map_err(|_| "connect timeout".to_string())?
        .map_err(|e| format!("connect failed: {e}"))?;

        let (mut send, mut recv) = conn
            .open_bi()
            .await
            .map_err(|e| format!("open_bi failed: {e}"))?;

        send.write_all(&(bytes.len() as u32).to_be_bytes())
            .await
            .map_err(|e| format!("write len failed: {e}"))?;
        send.write_all(&bytes)
            .await
            .map_err(|e| format!("write payload failed: {e}"))?;
        send.finish().map_err(|e| format!("finish failed: {e}"))?;

        let mut ack_len_buf = [0u8; 4];
        recv.read_exact(&mut ack_len_buf)
            .await
            .map_err(|e| format!("read ack len failed: {e}"))?;
        let ack_len = u32::from_be_bytes(ack_len_buf) as usize;
        let mut ack = vec![0u8; ack_len.min(1024 * 1024)];
        if !ack.is_empty() {
            recv.read_exact(&mut ack)
                .await
                .map_err(|e| format!("read ack failed: {e}"))?;
        }
        conn.close(0u32.into(), b"done");
        Ok(ack)
    });

    let rtt_us = start.elapsed().as_micros() as i64;
    if !out_rtt_us.is_null() {
        unsafe { *out_rtt_us = rtt_us };
    }

    match result {
        Ok(ack) => {
            if !out_response.is_null() && response_cap > 0 {
                let written = copy_bytes_to_out(&ack, out_response, response_cap);
                if !out_response_len.is_null() {
                    unsafe { *out_response_len = written.max(0) };
                }
            }
            tier
        }
        Err(_) => -3,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_recv_envelope(
    node: *const IcNetNode,
    out_buf: *mut u8,
    out_cap: i32,
) -> i32 {
    if node.is_null() {
        return -1;
    }
    let node = unsafe { &*node };
    let next = node.inbox.lock().ok().and_then(|mut q| q.pop_front());
    match next {
        Some(bytes) => copy_bytes_to_out(&bytes, out_buf, out_cap),
        None => 0,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_node_stop(node: *mut IcNetNode) {
    if node.is_null() {
        return;
    }
    let IcNetNode {
        runtime, router, ..
    } = *unsafe { Box::from_raw(node) };
    runtime.block_on(async move {
        let _ = router.shutdown().await;
    });
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;

    #[test]
    fn two_iroh_nodes_exchange_envelope_over_loopback_quic() {
        let seed_a =
            CString::new("1111111111111111111111111111111111111111111111111111111111111111")
                .unwrap();
        let seed_b =
            CString::new("2222222222222222222222222222222222222222222222222222222222222222")
                .unwrap();
        let relay = CString::new("loopback").unwrap();

        let node_a = ic_net_node_start(seed_a.as_ptr(), relay.as_ptr());
        let node_b = ic_net_node_start(seed_b.as_ptr(), relay.as_ptr());
        assert!(!node_a.is_null());
        assert!(!node_b.is_null());

        let mut addr_buf = [0u8; 256];
        let addr_len = ic_net_node_bound_addr(node_b, addr_buf.as_mut_ptr(), addr_buf.len() as i32);
        assert!(addr_len > 0);
        let target = CString::new(&addr_buf[..addr_len as usize]).unwrap();

        let payload = b"hello-iroh-quic-v17";
        let mut ack = [0u8; 64];
        let mut ack_len = 0i32;
        let mut rtt_us = 0i64;
        let tier = ic_net_send_envelope(
            node_a,
            target.as_ptr(),
            payload.as_ptr(),
            payload.len() as i32,
            ack.as_mut_ptr(),
            ack.len() as i32,
            &mut ack_len,
            &mut rtt_us,
        );
        assert_eq!(tier, 1);
        assert_eq!(&ack[..ack_len as usize], b"OK");
        assert!(rtt_us >= 0);

        let mut recv_buf = [0u8; 256];
        let recv_len = ic_net_recv_envelope(node_b, recv_buf.as_mut_ptr(), recv_buf.len() as i32);
        assert_eq!(recv_len, payload.len() as i32);
        assert_eq!(&recv_buf[..recv_len as usize], payload);

        ic_net_node_stop(node_a);
        ic_net_node_stop(node_b);
    }
}
