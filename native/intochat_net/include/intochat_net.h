#ifndef INTOCHAT_NET_H
#define INTOCHAT_NET_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct IcNetNode IcNetNode;
typedef struct IcMlsClient IcMlsClient;

/* Memory helpers for Dart/C# FFI */
uint8_t* ic_net_alloc(int32_t size);
void ic_net_free(uint8_t* ptr, int32_t size);

/* Iroh QUIC Node */
IcNetNode* ic_net_node_start(const char* ed25519_seed_hex, const char* relay_url);
int32_t ic_net_node_id(const IcNetNode* node, uint8_t* out_buf, int32_t out_cap);
int32_t ic_net_node_bound_addr(const IcNetNode* node, uint8_t* out_buf, int32_t out_cap);
int32_t ic_net_send_envelope(
    const IcNetNode* node,
    const char* target_addr,
    const uint8_t* payload,
    int32_t payload_len,
    uint8_t* out_response,
    int32_t response_cap,
    int32_t* out_response_len,
    int64_t* out_rtt_us);
int32_t ic_net_recv_envelope(const IcNetNode* node, uint8_t* out_buf, int32_t out_cap);
void ic_net_node_stop(IcNetNode* node);

/* iroh-blobs BLAKE3 verified streaming */
int32_t ic_net_blob_put(const IcNetNode* node, const uint8_t* data, int32_t data_len, uint8_t* out_hash_hex, int32_t out_cap);
int32_t ic_net_blob_fetch(const IcNetNode* node, const char* provider_addr, const char* hash_hex, uint8_t* out_buf, int32_t out_cap);

/* OpenMLS RFC 9420 */
IcMlsClient* ic_mls_client_create(const char* identity_utf8);
void ic_mls_client_free(IcMlsClient* client);
int32_t ic_mls_create_key_package(IcMlsClient* client, uint8_t* out_buf, int32_t out_cap);
int32_t ic_mls_group_create(IcMlsClient* client, const char* group_id_utf8);
int32_t ic_mls_group_add_member(
    IcMlsClient* client,
    const char* group_id_utf8,
    const uint8_t* key_package,
    int32_t kp_len,
    uint8_t* out_welcome,
    int32_t welcome_cap,
    uint8_t* out_commit,
    int32_t commit_cap,
    int32_t* out_welcome_len,
    int32_t* out_commit_len);
int32_t ic_mls_group_join_from_welcome(
    IcMlsClient* client,
    const uint8_t* welcome,
    int32_t welcome_len,
    uint8_t* out_group_id,
    int32_t group_id_cap);
int32_t ic_mls_group_encrypt(
    IcMlsClient* client,
    const char* group_id_utf8,
    const uint8_t* plaintext,
    int32_t pt_len,
    uint8_t* out_ciphertext,
    int32_t ct_cap);
int32_t ic_mls_group_decrypt(
    IcMlsClient* client,
    const char* group_id_utf8,
    const uint8_t* mls_msg,
    int32_t msg_len,
    uint8_t* out_plaintext,
    int32_t pt_cap);
int32_t ic_mls_group_export_secret(
    IcMlsClient* client,
    const char* group_id_utf8,
    const char* label_utf8,
    int32_t secret_len,
    uint8_t* out_secret);
int32_t ic_mls_group_remove_member(
    IcMlsClient* client,
    const char* group_id_utf8,
    const char* member_identity_utf8,
    uint8_t* out_commit,
    int32_t commit_cap);
int64_t ic_mls_group_epoch(IcMlsClient* client, const char* group_id_utf8);

#ifdef __cplusplus
}
#endif

#endif /* INTOCHAT_NET_H */
