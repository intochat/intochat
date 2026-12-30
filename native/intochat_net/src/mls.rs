use std::collections::HashMap;
use std::ffi::c_char;

use openmls::prelude::{tls_codec::*, *};
use openmls_basic_credential::SignatureKeyPair;
use openmls_rust_crypto::OpenMlsRustCrypto;

use crate::{copy_bytes_to_out, read_c_str};

const CIPHERSUITE: Ciphersuite = Ciphersuite::MLS_128_DHKEMX25519_AES128GCM_SHA256_Ed25519;

pub struct IcMlsClient {
    provider: OpenMlsRustCrypto,
    credential_with_key: CredentialWithKey,
    signer: SignatureKeyPair,
    groups: HashMap<String, MlsGroup>,
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_client_create(identity_utf8: *const c_char) -> *mut IcMlsClient {
    let identity = read_c_str(identity_utf8);
    if identity.is_empty() {
        return std::ptr::null_mut();
    }
    let provider = OpenMlsRustCrypto::default();
    let credential = BasicCredential::new(identity.into_bytes());
    let Ok(signer) = SignatureKeyPair::new(CIPHERSUITE.signature_algorithm()) else {
        return std::ptr::null_mut();
    };
    if signer.store(provider.storage()).is_err() {
        return std::ptr::null_mut();
    }
    let credential_with_key = CredentialWithKey {
        credential: credential.into(),
        signature_key: signer.public().into(),
    };
    Box::into_raw(Box::new(IcMlsClient {
        provider,
        credential_with_key,
        signer,
        groups: HashMap::new(),
    }))
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_client_free(client: *mut IcMlsClient) {
    if !client.is_null() {
        unsafe { drop(Box::from_raw(client)) };
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_create_key_package(
    client: *mut IcMlsClient,
    out_buf: *mut u8,
    out_cap: i32,
) -> i32 {
    if client.is_null() {
        return -1;
    }
    let client = unsafe { &mut *client };
    let Ok(bundle) = KeyPackage::builder().build(
        CIPHERSUITE,
        &client.provider,
        &client.signer,
        client.credential_with_key.clone(),
    ) else {
        return -2;
    };
    let Ok(bytes) = bundle.key_package().tls_serialize_detached() else {
        return -3;
    };
    copy_bytes_to_out(&bytes, out_buf, out_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_create(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
) -> i32 {
    if client.is_null() {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    if group_id_str.is_empty() {
        return -2;
    }
    let client = unsafe { &mut *client };
    let config = MlsGroupCreateConfig::builder()
        .ciphersuite(CIPHERSUITE)
        .use_ratchet_tree_extension(true)
        .build();
    let group_id = GroupId::from_slice(group_id_str.as_bytes());
    let Ok(group) = MlsGroup::new_with_group_id(
        &client.provider,
        &client.signer,
        &config,
        group_id,
        client.credential_with_key.clone(),
    ) else {
        return -3;
    };
    client.groups.insert(group_id_str, group);
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_add_member(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
    key_package: *const u8,
    kp_len: i32,
    out_welcome: *mut u8,
    welcome_cap: i32,
    out_commit: *mut u8,
    commit_cap: i32,
    out_welcome_len: *mut i32,
    out_commit_len: *mut i32,
) -> i32 {
    if client.is_null() || key_package.is_null() || kp_len <= 0 {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let client = unsafe { &mut *client };
    let Some(group) = client.groups.get_mut(&group_id_str) else {
        return -2;
    };
    let kp_slice = unsafe { std::slice::from_raw_parts(key_package, kp_len as usize) };
    let Ok(kp_in) = KeyPackageIn::tls_deserialize(&mut &kp_slice[..]) else {
        return -3;
    };
    let Ok(kp) = kp_in.validate(client.provider.crypto(), ProtocolVersion::Mls10) else {
        return -4;
    };
    let Ok((commit_out, welcome_out, _)) =
        group.add_members(&client.provider, &client.signer, std::slice::from_ref(&kp))
    else {
        return -5;
    };
    if group.merge_pending_commit(&client.provider).is_err() {
        return -6;
    }
    let Ok(welcome_bytes) = welcome_out.tls_serialize_detached() else {
        return -7;
    };
    let Ok(commit_bytes) = commit_out.tls_serialize_detached() else {
        return -8;
    };
    let w_written = copy_bytes_to_out(&welcome_bytes, out_welcome, welcome_cap);
    if w_written < 0 {
        return -9;
    }
    let c_written = copy_bytes_to_out(&commit_bytes, out_commit, commit_cap);
    if c_written < 0 {
        return -10;
    }
    if !out_welcome_len.is_null() {
        unsafe { *out_welcome_len = w_written };
    }
    if !out_commit_len.is_null() {
        unsafe { *out_commit_len = c_written };
    }
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_join_from_welcome(
    client: *mut IcMlsClient,
    welcome: *const u8,
    welcome_len: i32,
    out_group_id: *mut u8,
    group_id_cap: i32,
) -> i32 {
    if client.is_null() || welcome.is_null() || welcome_len <= 0 {
        return -1;
    }
    let client = unsafe { &mut *client };
    let w_slice = unsafe { std::slice::from_raw_parts(welcome, welcome_len as usize) };
    let Ok(mls_in) = MlsMessageIn::tls_deserialize(&mut &w_slice[..]) else {
        return -2;
    };
    let welcome_msg = match mls_in.extract() {
        MlsMessageBodyIn::Welcome(w) => w,
        _ => return -3,
    };
    let join_config = MlsGroupJoinConfig::builder().build();
    let Ok(staged) =
        StagedWelcome::new_from_welcome(&client.provider, &join_config, welcome_msg, None)
    else {
        return -4;
    };
    let Ok(group) = staged.into_group(&client.provider) else {
        return -5;
    };
    let gid = String::from_utf8_lossy(group.group_id().as_slice()).into_owned();
    client.groups.insert(gid.clone(), group);
    copy_bytes_to_out(gid.as_bytes(), out_group_id, group_id_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_encrypt(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
    plaintext: *const u8,
    pt_len: i32,
    out_ciphertext: *mut u8,
    ct_cap: i32,
) -> i32 {
    if client.is_null() || plaintext.is_null() || pt_len < 0 {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let client = unsafe { &mut *client };
    let Some(group) = client.groups.get_mut(&group_id_str) else {
        return -2;
    };
    let pt_slice = unsafe { std::slice::from_raw_parts(plaintext, pt_len as usize) };
    let Ok(msg_out) = group.create_message(&client.provider, &client.signer, pt_slice) else {
        return -3;
    };
    let Ok(ct_bytes) = msg_out.tls_serialize_detached() else {
        return -4;
    };
    copy_bytes_to_out(&ct_bytes, out_ciphertext, ct_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_decrypt(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
    mls_msg: *const u8,
    msg_len: i32,
    out_plaintext: *mut u8,
    pt_cap: i32,
) -> i32 {
    if client.is_null() || mls_msg.is_null() || msg_len <= 0 {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let client = unsafe { &mut *client };
    let Some(group) = client.groups.get_mut(&group_id_str) else {
        return -2;
    };
    let msg_slice = unsafe { std::slice::from_raw_parts(mls_msg, msg_len as usize) };
    let Ok(mls_in) = MlsMessageIn::tls_deserialize(&mut &msg_slice[..]) else {
        return -3;
    };
    let protocol_msg: ProtocolMessage = match mls_in.extract() {
        MlsMessageBodyIn::PrivateMessage(pm) => pm.into(),
        MlsMessageBodyIn::PublicMessage(pm) => pm.into(),
        _ => return -4,
    };
    let Ok(processed) = group.process_message(&client.provider, protocol_msg) else {
        return -5;
    };
    match processed.into_content() {
        ProcessedMessageContent::ApplicationMessage(app_msg) => {
            let bytes = app_msg.into_bytes();
            copy_bytes_to_out(&bytes, out_plaintext, pt_cap)
        }
        ProcessedMessageContent::StagedCommitMessage(staged_commit) => {
            if group
                .merge_staged_commit(&client.provider, *staged_commit)
                .is_err()
            {
                return -6;
            }
            0
        }
        _ => 0,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_export_secret(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
    label_utf8: *const c_char,
    secret_len: i32,
    out_secret: *mut u8,
) -> i32 {
    if client.is_null() || out_secret.is_null() || secret_len <= 0 {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let label = read_c_str(label_utf8);
    let client = unsafe { &mut *client };
    let Some(group) = client.groups.get(&group_id_str) else {
        return -2;
    };
    let Ok(secret) =
        group.export_secret(client.provider.crypto(), &label, &[], secret_len as usize)
    else {
        return -3;
    };
    copy_bytes_to_out(secret.as_ref(), out_secret, secret_len)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_remove_member(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
    member_identity_utf8: *const c_char,
    out_commit: *mut u8,
    commit_cap: i32,
) -> i32 {
    if client.is_null() {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let target_identity = read_c_str(member_identity_utf8);
    if group_id_str.is_empty() || target_identity.is_empty() {
        return -2;
    }
    let client = unsafe { &mut *client };
    let Some(group) = client.groups.get_mut(&group_id_str) else {
        return -3;
    };

    let target_leaf = group.members().find_map(|m| {
        if let Ok(basic) = BasicCredential::try_from(m.credential)
            && basic.identity() == target_identity.as_bytes()
        {
            Some(m.index)
        } else {
            None
        }
    });
    let Some(leaf_index) = target_leaf else {
        return -4;
    };

    let Ok((commit_out, _, _)) =
        group.remove_members(&client.provider, &client.signer, &[leaf_index])
    else {
        return -5;
    };
    if group.merge_pending_commit(&client.provider).is_err() {
        return -6;
    }
    let Ok(commit_bytes) = commit_out.tls_serialize_detached() else {
        return -7;
    };
    copy_bytes_to_out(&commit_bytes, out_commit, commit_cap)
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_mls_group_epoch(
    client: *mut IcMlsClient,
    group_id_utf8: *const c_char,
) -> i64 {
    if client.is_null() {
        return -1;
    }
    let group_id_str = read_c_str(group_id_utf8);
    let client = unsafe { &mut *client };
    match client.groups.get(&group_id_str) {
        Some(g) => g.epoch().as_u64() as i64,
        None => -2,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;

    #[test]
    fn openmls_two_party_handshake_encrypt_decrypt_and_export_secret() {
        let alice_id = CString::new("alice@intochat").unwrap();
        let bob_id = CString::new("bob@intochat").unwrap();
        let group_id = CString::new("space-design-sync").unwrap();
        let label = CString::new("intochat-sframe-v1:1").unwrap();

        let alice = ic_mls_client_create(alice_id.as_ptr());
        let bob = ic_mls_client_create(bob_id.as_ptr());
        assert!(!alice.is_null() && !bob.is_null());

        assert_eq!(ic_mls_group_create(alice, group_id.as_ptr()), 0);

        let mut bob_kp = vec![0u8; 4096];
        let kp_len = ic_mls_create_key_package(bob, bob_kp.as_mut_ptr(), bob_kp.len() as i32);
        assert!(kp_len > 0);

        let mut welcome = vec![0u8; 8192];
        let mut commit = vec![0u8; 8192];
        let mut welcome_len = 0i32;
        let mut commit_len = 0i32;
        assert_eq!(
            ic_mls_group_add_member(
                alice,
                group_id.as_ptr(),
                bob_kp.as_ptr(),
                kp_len,
                welcome.as_mut_ptr(),
                welcome.len() as i32,
                commit.as_mut_ptr(),
                commit.len() as i32,
                &mut welcome_len,
                &mut commit_len,
            ),
            0
        );
        assert!(welcome_len > 0);

        let mut joined_gid = [0u8; 128];
        let gid_len = ic_mls_group_join_from_welcome(
            bob,
            welcome.as_ptr(),
            welcome_len,
            joined_gid.as_mut_ptr(),
            joined_gid.len() as i32,
        );
        assert_eq!(
            std::str::from_utf8(&joined_gid[..gid_len as usize]).unwrap(),
            "space-design-sync"
        );
        assert_eq!(ic_mls_group_epoch(alice, group_id.as_ptr()), 1);
        assert_eq!(ic_mls_group_epoch(bob, group_id.as_ptr()), 1);

        let msg = b"zero-knowledge E2EE message";
        let mut ct = vec![0u8; 4096];
        let ct_len = ic_mls_group_encrypt(
            alice,
            group_id.as_ptr(),
            msg.as_ptr(),
            msg.len() as i32,
            ct.as_mut_ptr(),
            ct.len() as i32,
        );
        assert!(ct_len > 0);

        let mut pt = vec![0u8; 4096];
        let pt_len = ic_mls_group_decrypt(
            bob,
            group_id.as_ptr(),
            ct.as_ptr(),
            ct_len,
            pt.as_mut_ptr(),
            pt.len() as i32,
        );
        assert_eq!(&pt[..pt_len as usize], msg);

        let mut sec_a = [0u8; 32];
        let mut sec_b = [0u8; 32];
        assert_eq!(
            ic_mls_group_export_secret(
                alice,
                group_id.as_ptr(),
                label.as_ptr(),
                32,
                sec_a.as_mut_ptr()
            ),
            32
        );
        assert_eq!(
            ic_mls_group_export_secret(
                bob,
                group_id.as_ptr(),
                label.as_ptr(),
                32,
                sec_b.as_mut_ptr()
            ),
            32
        );
        assert_eq!(sec_a, sec_b);

        ic_mls_client_free(alice);
        ic_mls_client_free(bob);
    }

    #[test]
    fn openmls_three_party_remove_evicts_member_and_rotates_secret() {
        let alice_id = CString::new("alice@intochat").unwrap();
        let bob_id = CString::new("bob@intochat").unwrap();
        let ai_id = CString::new("room-safe-ai@intochat").unwrap();
        let group_id = CString::new("space-room-safe-ai").unwrap();
        let label = CString::new("intochat-sframe-v1:3").unwrap();

        let alice = ic_mls_client_create(alice_id.as_ptr());
        let bob = ic_mls_client_create(bob_id.as_ptr());
        let ai = ic_mls_client_create(ai_id.as_ptr());
        assert!(!alice.is_null() && !bob.is_null() && !ai.is_null());

        assert_eq!(ic_mls_group_create(alice, group_id.as_ptr()), 0);

        // Add Bob (epoch 1)
        let mut bob_kp = vec![0u8; 4096];
        let bob_kp_len = ic_mls_create_key_package(bob, bob_kp.as_mut_ptr(), bob_kp.len() as i32);
        let mut w1 = vec![0u8; 8192];
        let mut c1 = vec![0u8; 8192];
        let (mut w1_len, mut c1_len) = (0, 0);
        assert_eq!(
            ic_mls_group_add_member(
                alice,
                group_id.as_ptr(),
                bob_kp.as_ptr(),
                bob_kp_len,
                w1.as_mut_ptr(),
                w1.len() as i32,
                c1.as_mut_ptr(),
                c1.len() as i32,
                &mut w1_len,
                &mut c1_len
            ),
            0
        );
        let mut gid_buf = [0u8; 128];
        assert!(
            ic_mls_group_join_from_welcome(
                bob,
                w1.as_ptr(),
                w1_len,
                gid_buf.as_mut_ptr(),
                gid_buf.len() as i32
            ) > 0
        );

        // Add Room-Safe AI (epoch 2)
        let mut ai_kp = vec![0u8; 4096];
        let ai_kp_len = ic_mls_create_key_package(ai, ai_kp.as_mut_ptr(), ai_kp.len() as i32);
        let mut w2 = vec![0u8; 8192];
        let mut c2 = vec![0u8; 8192];
        let (mut w2_len, mut c2_len) = (0, 0);
        assert_eq!(
            ic_mls_group_add_member(
                alice,
                group_id.as_ptr(),
                ai_kp.as_ptr(),
                ai_kp_len,
                w2.as_mut_ptr(),
                w2.len() as i32,
                c2.as_mut_ptr(),
                c2.len() as i32,
                &mut w2_len,
                &mut c2_len
            ),
            0
        );
        assert!(
            ic_mls_group_join_from_welcome(
                ai,
                w2.as_ptr(),
                w2_len,
                gid_buf.as_mut_ptr(),
                gid_buf.len() as i32
            ) > 0
        );
        let mut dummy = vec![0u8; 128];
        assert_eq!(
            ic_mls_group_decrypt(
                bob,
                group_id.as_ptr(),
                c2.as_ptr(),
                c2_len,
                dummy.as_mut_ptr(),
                dummy.len() as i32
            ),
            0
        );
        assert_eq!(ic_mls_group_epoch(alice, group_id.as_ptr()), 2);
        assert_eq!(ic_mls_group_epoch(bob, group_id.as_ptr()), 2);

        // Revoke Room-Safe AI (epoch 3)
        let mut rem_commit = vec![0u8; 8192];
        let rem_len = ic_mls_group_remove_member(
            alice,
            group_id.as_ptr(),
            ai_id.as_ptr(),
            rem_commit.as_mut_ptr(),
            rem_commit.len() as i32,
        );
        assert!(rem_len > 0);
        assert_eq!(
            ic_mls_group_decrypt(
                bob,
                group_id.as_ptr(),
                rem_commit.as_ptr(),
                rem_len,
                dummy.as_mut_ptr(),
                dummy.len() as i32
            ),
            0
        );
        assert_eq!(ic_mls_group_epoch(alice, group_id.as_ptr()), 3);
        assert_eq!(ic_mls_group_epoch(bob, group_id.as_ptr()), 3);

        // Post-revocation message: Bob decrypts, evicted AI cannot decrypt
        let secret_msg = b"post-revocation-private-message";
        let mut ct = vec![0u8; 4096];
        let ct_len = ic_mls_group_encrypt(
            alice,
            group_id.as_ptr(),
            secret_msg.as_ptr(),
            secret_msg.len() as i32,
            ct.as_mut_ptr(),
            ct.len() as i32,
        );
        assert!(ct_len > 0);

        let mut pt_bob = vec![0u8; 4096];
        let pt_bob_len = ic_mls_group_decrypt(
            bob,
            group_id.as_ptr(),
            ct.as_ptr(),
            ct_len,
            pt_bob.as_mut_ptr(),
            pt_bob.len() as i32,
        );
        assert_eq!(&pt_bob[..pt_bob_len as usize], secret_msg);

        let mut pt_ai = vec![0u8; 4096];
        assert!(
            ic_mls_group_decrypt(
                ai,
                group_id.as_ptr(),
                ct.as_ptr(),
                ct_len,
                pt_ai.as_mut_ptr(),
                pt_ai.len() as i32
            ) < 0
        );

        // Epoch 3 exported SFrame secret matches for Alice and Bob
        let (mut s_a, mut s_b) = ([0u8; 32], [0u8; 32]);
        assert_eq!(
            ic_mls_group_export_secret(
                alice,
                group_id.as_ptr(),
                label.as_ptr(),
                32,
                s_a.as_mut_ptr()
            ),
            32
        );
        assert_eq!(
            ic_mls_group_export_secret(
                bob,
                group_id.as_ptr(),
                label.as_ptr(),
                32,
                s_b.as_mut_ptr()
            ),
            32
        );
        assert_eq!(s_a, s_b);

        ic_mls_client_free(alice);
        ic_mls_client_free(bob);
        ic_mls_client_free(ai);
    }
}
