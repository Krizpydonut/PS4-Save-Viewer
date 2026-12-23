#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>

/* FreeBSD / Orbis x86_64 syscalls */
#define SYS_READ            3
#define SYS_WRITE           4
#define SYS_OPEN            5
#define SYS_CLOSE           6
#define SYS_UNLINK          10
#define SYS_KEXEC           11
#define SYS_MKNOD           14
#define SYS_SETUID          23
#define SYS_GETUID          24
#define SYS_IOCTL           54
#define SYS_MKDIR           136
#define SYS_RMDIR           137
#define SYS_STAT            188
#define SYS_GETDENTS        272
#define SYS_DYNLIB_DLSYM    591
#define SYS_DYNLIB_LOAD_PRX 594

#define O_RDONLY  0x0000
#define O_WRONLY  0x0001
#define O_RDWR    0x0002
#define O_CREAT   0x0200
#define O_TRUNC   0x0400

#define S_IFMT    0170000
#define S_IFCHR   0020000
#define S_IFDIR   0040000
#define S_IFREG   0100000

#define DT_DIR    4
#define DT_REG    8

#define ENC_SEALEDKEY_LEN 0x60
#define DEC_SEALEDKEY_LEN 0x20
#define IOCTL_SBL_DECRYPT 0xc0845302UL

#define BASE_DIR    "/data/decryptedSaves"
#define JOB_PATH    "/data/decryptedSaves/.job.txt"
#define STATUS_PATH "/data/decryptedSaves/.status.txt"
#define MNT_BASE    "/data/decryptedSaves/_mnt"

typedef struct {
    uint32_t d_fileno;
    uint16_t d_reclen;
    uint8_t  d_type;
    uint8_t  d_namlen;
    char     d_name[256];
} orbis_dirent_t;

typedef struct {
    int64_t tv_sec;
    int64_t tv_nsec;
} orbis_timespec_t;

typedef struct {
    uint32_t st_dev;
    uint32_t st_ino;
    uint16_t st_mode;
    uint16_t st_nlink;
    uint32_t st_uid;
    uint32_t st_gid;
    uint32_t st_rdev;
    orbis_timespec_t st_atim;
    orbis_timespec_t st_mtim;
    orbis_timespec_t st_ctim;
    int64_t  st_size;
    int64_t  st_blocks;
    uint32_t st_blksize;
    uint32_t st_flags;
    uint32_t st_gen;
    orbis_timespec_t st_birthtim;
    uint8_t  _pad[16];
} orbis_stat_t;

typedef struct {
    int32_t type;
    int32_t reqId;
    int32_t priority;
    int32_t msgId;
    int32_t targetId;
    int32_t userId;
    int32_t unk1;
    int32_t unk2;
    int32_t appId;
    int32_t errorNum;
    int32_t unk3;
    uint8_t useIconImageUri;
    char    message[1024];
    char    iconUri[1024];
    char    unk[1024];
} orbis_notify_req_t;

typedef struct {
    bool    readOnly;
    char*   budgetid;
    uint8_t reserved[64];
} mount_savedata_opt_t;

typedef struct {
    bool    dummy;
    uint8_t reserved[64];
} umount_savedata_opt_t;

typedef struct {
    int       uid;
    int       ruid;
    int       svuid;
    int       rgid;
    int       svgid;
    uintptr_t prison;
    uintptr_t cdir;
    uintptr_t rdir;
    uintptr_t jdir;
    uint64_t  sceProcType;
    uint64_t  sonyCred;
    uint64_t  sceProcCap;
} jbc_cred_t;

/* Raw syscall gate returning negative -errno on CF=1 */
__attribute__((naked))
static int64_t raw_syscall6(int64_t num, int64_t a1, int64_t a2, int64_t a3, int64_t a4, int64_t a5)
{
    __asm__ volatile(
        ".intel_syntax noprefix\n"
        "mov rax, rdi\n"
        "mov rdi, rsi\n"
        "mov rsi, rdx\n"
        "mov rdx, rcx\n"
        "mov r10, r8\n"
        "mov r8, r9\n"
        "syscall\n"
        "jae 1f\n"
        "neg rax\n"
        "ret\n"
        "1:\n"
        "ret\n"
        ".att_syntax prefix\n"
    );
}

static inline int sys_read(int fd, void* buf, size_t len) {
    return (int)raw_syscall6(SYS_READ, (int64_t)fd, (int64_t)buf, (int64_t)len, 0, 0);
}
static inline int sys_write(int fd, const void* buf, size_t len) {
    return (int)raw_syscall6(SYS_WRITE, (int64_t)fd, (int64_t)buf, (int64_t)len, 0, 0);
}
static inline int sys_open(const char* path, int flags, int mode) {
    return (int)raw_syscall6(SYS_OPEN, (int64_t)path, (int64_t)flags, (int64_t)mode, 0, 0);
}
static inline int sys_close(int fd) {
    return (int)raw_syscall6(SYS_CLOSE, (int64_t)fd, 0, 0, 0, 0);
}
static inline int sys_kexec(void* fn, void* arg) {
    return (int)raw_syscall6(SYS_KEXEC, (int64_t)fn, (int64_t)arg, 0, 0, 0);
}
static inline int sys_mknod(const char* path, uint32_t mode, uint32_t dev) {
    return (int)raw_syscall6(SYS_MKNOD, (int64_t)path, (int64_t)mode, (int64_t)dev, 0, 0);
}
static inline int sys_setuid(int uid) {
    return (int)raw_syscall6(SYS_SETUID, (int64_t)uid, 0, 0, 0, 0);
}
static inline int sys_getuid(void) {
    return (int)raw_syscall6(SYS_GETUID, 0, 0, 0, 0, 0);
}
static inline int sys_ioctl(int fd, uint64_t req, void* arg) {
    return (int)raw_syscall6(SYS_IOCTL, (int64_t)fd, (int64_t)req, (int64_t)arg, 0, 0);
}
static inline int sys_mkdir(const char* path, int mode) {
    return (int)raw_syscall6(SYS_MKDIR, (int64_t)path, (int64_t)mode, 0, 0, 0);
}
static inline int sys_rmdir(const char* path) {
    return (int)raw_syscall6(SYS_RMDIR, (int64_t)path, 0, 0, 0, 0);
}
static inline int sys_stat(const char* path, orbis_stat_t* st) {
    return (int)raw_syscall6(SYS_STAT, (int64_t)path, (int64_t)st, 0, 0, 0);
}
static inline int sys_getdents(int fd, void* buf, size_t len) {
    return (int)raw_syscall6(SYS_GETDENTS, (int64_t)fd, (int64_t)buf, (int64_t)len, 0, 0);
}
static inline int sys_dynlib_dlsym(int handle, const char* sym, void** addr) {
    return (int)raw_syscall6(SYS_DYNLIB_DLSYM, (int64_t)handle, (int64_t)sym, (int64_t)addr, 0, 0);
}
static inline int sys_dynlib_load_prx(const char* path, int flags, int* handle_out) {
    return (int)raw_syscall6(SYS_DYNLIB_LOAD_PRX, (int64_t)path, (int64_t)flags, (int64_t)handle_out, 0, 0);
}

/* Minimal freestanding string & memory helpers */
static void p_memset(void* dst, int v, size_t n) {
    uint8_t* p = (uint8_t*)dst;
    while (n--) *p++ = (uint8_t)v;
}

static void p_memcpy(void* dst, const void* src, size_t n) {
    uint8_t* d = (uint8_t*)dst;
    const uint8_t* s = (const uint8_t*)src;
    while (n--) *d++ = *s++;
}

static size_t p_strlen(const char* s) {
    size_t n = 0;
    while (s && s[n]) n++;
    return n;
}

static void p_strcpy(char* dst, const char* src, size_t dst_sz) {
    if (!dst || dst_sz == 0) return;
    size_t i = 0;
    if (src) {
        while (src[i] && i + 1 < dst_sz) {
            dst[i] = src[i];
            i++;
        }
    }
    dst[i] = '\0';
}

static void p_strcat(char* dst, const char* src, size_t dst_sz) {
    if (!dst || !src || dst_sz == 0) return;
    size_t cur = p_strlen(dst);
    size_t i = 0;
    while (src[i] && cur + i + 1 < dst_sz) {
        dst[cur + i] = src[i];
        i++;
    }
    dst[cur + i] = '\0';
}

static int p_strcmp(const char* a, const char* b) {
    while (*a && *a == *b) { a++; b++; }
    return (unsigned char)*a - (unsigned char)*b;
}

static int p_strncmp(const char* a, const char* b, size_t n) {
    for (size_t i = 0; i < n; i++) {
        if (a[i] != b[i] || a[i] == '\0')
            return (unsigned char)a[i] - (unsigned char)b[i];
    }
    return 0;
}

static void append_int(char* dst, size_t dst_sz, int64_t val) {
    char tmp[32];
    int idx = 0;
    uint64_t u;
    if (val < 0) {
        p_strcat(dst, "-", dst_sz);
        u = (uint64_t)(-val);
    } else {
        u = (uint64_t)val;
    }
    if (u == 0) {
        tmp[idx++] = '0';
    } else {
        while (u > 0 && idx < 30) {
            tmp[idx++] = (char)('0' + (u % 10));
            u /= 10;
        }
    }
    char rev[32];
    int r = 0;
    while (idx > 0) rev[r++] = tmp[--idx];
    rev[r] = '\0';
    p_strcat(dst, rev, dst_sz);
}

static void append_hex32(char* dst, size_t dst_sz, uint32_t val) {
    char hex[12];
    hex[0] = '0';
    hex[1] = 'x';
    for (int i = 0; i < 8; i++) {
        uint32_t nib = (val >> ((7 - i) * 4)) & 0xF;
        hex[2 + i] = (char)(nib < 10 ? ('0' + nib) : ('A' + nib - 10));
    }
    hex[10] = '\0';
    p_strcat(dst, hex, dst_sz);
}

/* Kernel RW helpers via kexec (only used when privilege escalation is needed) */
static int k_kcall(void* td, uint64_t** uap) {
    (void)td;
    uint64_t* args = uap[1];
    uint64_t (*fn)(uint64_t, uint64_t, uint64_t, uint64_t, uint64_t, uint64_t) =
        (uint64_t (*)(uint64_t, uint64_t, uint64_t, uint64_t, uint64_t, uint64_t))args[0];
    args[0] = fn(args[1], args[2], args[3], args[4], args[5], args[6]);
    return 0;
}

static uint64_t krw_kcall(uint64_t fn, uint64_t a1, uint64_t a2, uint64_t a3) {
    uint64_t uap[7];
    p_memset(uap, 0, sizeof(uap));
    uap[0] = fn;
    uap[1] = a1;
    uap[2] = a2;
    uap[3] = a3;
    sys_kexec(k_kcall, uap);
    return uap[0];
}

__attribute__((naked))
static uintptr_t k_get_td(void) {
    __asm__ volatile(
        ".intel_syntax noprefix\n"
        "mov rax, gs:0\n"
        "ret\n"
        ".att_syntax prefix\n"
    );
}

__attribute__((naked))
static void k_kcpy(uintptr_t dst, uintptr_t src, size_t sz) {
    __asm__ volatile(
        ".intel_syntax noprefix\n"
        "mov rcx, rdx\n"
        "rep movsb\n"
        "ret\n"
        ".att_syntax prefix\n"
    );
}

static int krw_memcpy(uintptr_t dst, uintptr_t src, size_t sz) {
    if (sz == 0) return 0;
    krw_kcall((uintptr_t)k_kcpy, (uint64_t)dst, (uint64_t)src, (uint64_t)sz);
    return 0;
}

static uint64_t krw_read64(uintptr_t p) {
    uint64_t val = 0;
    krw_memcpy((uintptr_t)&val, p, sizeof(val));
    return val;
}

static int jbc_read_cred(jbc_cred_t* ans) {
    uintptr_t td = (uintptr_t)krw_kcall((uintptr_t)k_get_td, 0, 0, 0);
    uintptr_t proc = krw_read64(td + 8);
    uintptr_t ucred = krw_read64(proc + 0x40);
    uintptr_t fd = krw_read64(proc + 0x48);
    if (!ucred || !fd) return -1;

    krw_memcpy((uintptr_t)&ans->uid, ucred + 4, (uintptr_t)(1 + &ans->svuid) - (uintptr_t)&ans->uid);
    krw_memcpy((uintptr_t)&ans->rgid, ucred + 20, (uintptr_t)(1 + &ans->svgid) - (uintptr_t)&ans->rgid);
    krw_memcpy((uintptr_t)&ans->prison, ucred + 0x30, sizeof(ans->prison));
    krw_memcpy((uintptr_t)&ans->cdir, fd + 0x10, (uintptr_t)(1 + &ans->jdir) - (uintptr_t)&ans->cdir);
    krw_memcpy((uintptr_t)&ans->sceProcType, ucred + 88, (uintptr_t)(1 + &ans->sceProcCap) - (uintptr_t)&ans->sceProcType);
    return 0;
}

static int jbc_write_cred(const jbc_cred_t* c) {
    uintptr_t td = (uintptr_t)krw_kcall((uintptr_t)k_get_td, 0, 0, 0);
    uintptr_t proc = krw_read64(td + 8);
    uintptr_t ucred = krw_read64(proc + 0x40);
    uintptr_t fd = krw_read64(proc + 0x48);
    if (!ucred || !fd) return -1;

    krw_memcpy(ucred + 4, (uintptr_t)&c->uid, (uintptr_t)(1 + &c->svuid) - (uintptr_t)&c->uid);
    krw_memcpy(ucred + 20, (uintptr_t)&c->rgid, (uintptr_t)(1 + &c->svgid) - (uintptr_t)&c->rgid);
    krw_memcpy(ucred + 0x30, (uintptr_t)&c->prison, sizeof(c->prison));
    krw_memcpy(fd + 0x10, (uintptr_t)&c->cdir, (uintptr_t)(1 + &c->jdir) - (uintptr_t)&c->cdir);
    krw_memcpy(ucred + 88, (uintptr_t)&c->sceProcType, (uintptr_t)(1 + &c->sceProcCap) - (uintptr_t)&c->sceProcType);
    return 0;
}

static uintptr_t find_pid1_ucred_root(uintptr_t* out_prison0, uintptr_t* out_rootvnode) {
    uintptr_t td = (uintptr_t)krw_kcall((uintptr_t)k_get_td, 0, 0, 0);
    uintptr_t proc = krw_read64(td + 8);
    for (int guard = 0; guard < 4096 && proc; guard++) {
        int pid = 0;
        krw_memcpy((uintptr_t)&pid, proc + 0xb0, sizeof(pid));
        if (pid == 1) {
            uintptr_t ucred = krw_read64(proc + 0x40);
            uintptr_t fd = krw_read64(proc + 0x48);
            *out_prison0 = krw_read64(ucred + 0x30);
            *out_rootvnode = krw_read64(fd + 0x18);
            return 1;
        }
        proc = krw_read64(proc);
    }
    return 0;
}

static jbc_cred_t g_orig_cred;
static bool g_cred_elevated = false;

static void try_elevate_vsh_cred(void) {
    if (g_cred_elevated) return;
    if (jbc_read_cred(&g_orig_cred) != 0) return;

    uintptr_t prison0 = 0, rootvnode = 0;
    if (!find_pid1_ucred_root(&prison0, &rootvnode)) return;

    jbc_cred_t elevated = g_orig_cred;
    elevated.uid = elevated.ruid = elevated.svuid = 0;
    elevated.rgid = elevated.svgid = 0;
    if (prison0) elevated.prison = prison0;
    if (rootvnode) elevated.cdir = elevated.rdir = elevated.jdir = rootvnode;
    elevated.sceProcType = 0x3801000000000013ULL;
    elevated.sonyCred = 0xffffffffffffffffULL;
    elevated.sceProcCap = 0xffffffffffffffffULL;

    if (jbc_write_cred(&elevated) == 0) {
        g_cred_elevated = true;
    }
    sys_setuid(0);
}

static void restore_cred_if_elevated(void) {
    if (g_cred_elevated) {
        jbc_write_cred(&g_orig_cred);
        g_cred_elevated = false;
    }
}

/* Dynamic function pointers */
static int (*p_sceKernelLoadStartModule)(const char*, size_t, const void*, uint32_t, void*, void*) = NULL;
static int (*p_sceKernelSendNotificationRequest)(int32_t, orbis_notify_req_t*, size_t, int32_t) = NULL;
static int (*p_sceFsInitMountSaveDataOpt)(mount_savedata_opt_t*) = NULL;
static int (*p_sceFsMountSaveData)(mount_savedata_opt_t*, const char*, const char*, uint8_t[DEC_SEALEDKEY_LEN]) = NULL;
static int (*p_sceFsInitUmountSaveDataOpt)(umount_savedata_opt_t*) = NULL;
static int (*p_sceFsUmountSaveData)(umount_savedata_opt_t*, const char*, int, bool) = NULL;

static void* resolve_libkernel_sym(const char* sym) {
    int handles[3] = { 0x2001, 0x1, 0x2 };
    for (int i = 0; i < 3; i++) {
        void* addr = NULL;
        if (sys_dynlib_dlsym(handles[i], sym, &addr) == 0 && addr != NULL)
            return addr;
    }
    return NULL;
}

static void notify_ps4(const char* msg) {
    if (!p_sceKernelSendNotificationRequest || !msg) return;
    orbis_notify_req_t req;
    p_memset(&req, 0, sizeof(req));
    req.type = 0;
    req.reqId = 0;
    req.targetId = -1;
    req.useIconImageUri = 0;
    p_strcpy(req.message, msg, sizeof(req.message));
    p_sceKernelSendNotificationRequest(0, &req, sizeof(req), 0);
}

static int file_exists(const char* path) {
    orbis_stat_t st;
    p_memset(&st, 0, sizeof(st));
    return sys_stat(path, &st) == 0;
}

static void mkdir_recursive(const char* path) {
    char tmp[512];
    p_strcpy(tmp, path, sizeof(tmp));
    size_t len = p_strlen(tmp);
    while (len > 1 && tmp[len - 1] == '/') {
        tmp[--len] = '\0';
    }
    for (size_t i = 1; i < len; i++) {
        if (tmp[i] == '/') {
            tmp[i] = '\0';
            sys_mkdir(tmp, 0777);
            tmp[i] = '/';
        }
    }
    sys_mkdir(tmp, 0777);
}

static void write_status(const char* state, int files_copied, const char* out_dir, const char* msg, int err_code) {
    char buf[1024];
    p_memset(buf, 0, sizeof(buf));
    p_strcpy(buf, "STATE=", sizeof(buf));
    p_strcat(buf, state, sizeof(buf));
    p_strcat(buf, "\nFILES=", sizeof(buf));
    append_int(buf, sizeof(buf), files_copied);
    if (out_dir && out_dir[0]) {
        p_strcat(buf, "\nOUT_DIR=", sizeof(buf));
        p_strcat(buf, out_dir, sizeof(buf));
    }
    if (err_code != 0) {
        p_strcat(buf, "\nCODE=", sizeof(buf));
        append_int(buf, sizeof(buf), err_code);
    }
    if (msg && msg[0]) {
        p_strcat(buf, "\nMSG=", sizeof(buf));
        p_strcat(buf, msg, sizeof(buf));
    }
    p_strcat(buf, "\n", sizeof(buf));

    int fd = sys_open(STATUS_PATH, O_WRONLY | O_CREAT | O_TRUNC, 0666);
    if (fd >= 0) {
        sys_write(fd, buf, p_strlen(buf));
        sys_close(fd);
    }
}

static int read_job_file(char* user_id, size_t uid_sz,
                         char* title_id, size_t tid_sz,
                         char* dir_name, size_t dir_sz,
                         char* out_dir, size_t out_sz) {
    int fd = sys_open(JOB_PATH, O_RDONLY, 0);
    if (fd < 0) return -1;

    char buf[2048];
    p_memset(buf, 0, sizeof(buf));
    int total = 0;
    while (total < (int)sizeof(buf) - 1) {
        int r = sys_read(fd, buf + total, (size_t)(sizeof(buf) - 1 - total));
        if (r <= 0) break;
        total += r;
    }
    sys_close(fd);
    buf[total] = '\0';

    user_id[0] = '\0';
    title_id[0] = '\0';
    dir_name[0] = '\0';
    out_dir[0] = '\0';

    int pos = 0;
    while (pos < total) {
        int line_start = pos;
        while (pos < total && buf[pos] != '\n' && buf[pos] != '\r') pos++;
        buf[pos] = '\0';
        while (pos < total && (buf[pos] == '\n' || buf[pos] == '\r' || buf[pos] == '\0')) pos++;

        const char* line = buf + line_start;
        if (p_strncmp(line, "USER_ID=", 8) == 0)
            p_strcpy(user_id, line + 8, uid_sz);
        else if (p_strncmp(line, "TITLE_ID=", 9) == 0)
            p_strcpy(title_id, line + 9, tid_sz);
        else if (p_strncmp(line, "DIR_NAME=", 9) == 0)
            p_strcpy(dir_name, line + 9, dir_sz);
        else if (p_strncmp(line, "OUT_DIR=", 8) == 0)
            p_strcpy(out_dir, line + 8, out_sz);
    }

    if (!user_id[0] || !title_id[0] || !dir_name[0] || !out_dir[0])
        return -2;
    return 0;
}

static int ensure_device_node(const char* dev_path) {
    orbis_stat_t st;
    p_memset(&st, 0, sizeof(st));
    if (sys_stat(dev_path, &st) != 0)
        return -1;
    sys_mknod(dev_path, S_IFCHR | 0777, st.st_rdev);
    return 0;
}

static int load_vsh_mount_libs(void) {
    int sys = -1;
    if (p_sceKernelLoadStartModule) {
        sys = p_sceKernelLoadStartModule("/system/priv/lib/libSceFsInternalForVsh.sprx", 0, NULL, 0, NULL, NULL);
    } else {
        if (sys_dynlib_load_prx("/system/priv/lib/libSceFsInternalForVsh.sprx", 0, &sys) != 0)
            sys = -1;
    }

    if (sys < 0) return -1;

    sys_dynlib_dlsym(sys, "sceFsInitMountSaveDataOpt", (void**)&p_sceFsInitMountSaveDataOpt);
    sys_dynlib_dlsym(sys, "sceFsMountSaveData", (void**)&p_sceFsMountSaveData);
    sys_dynlib_dlsym(sys, "sceFsInitUmountSaveDataOpt", (void**)&p_sceFsInitUmountSaveDataOpt);
    sys_dynlib_dlsym(sys, "sceFsUmountSaveData", (void**)&p_sceFsUmountSaveData);

    if (!p_sceFsInitMountSaveDataOpt || !p_sceFsMountSaveData ||
        !p_sceFsInitUmountSaveDataOpt || !p_sceFsUmountSaveData)
        return -2;

    return 0;
}

static int decrypt_sealed_key_file(const char* key_path, uint8_t dec_key[DEC_SEALEDKEY_LEN]) {
    uint8_t data[0x100];
    p_memset(data, 0, sizeof(data));

    int fd = sys_open(key_path, O_RDONLY, 0);
    if (fd < 0) return -100;
    int rd = sys_read(fd, data, ENC_SEALEDKEY_LEN);
    sys_close(fd);
    if (rd != ENC_SEALEDKEY_LEN) return -101;

    int sbl = sys_open("/dev/sbl_srv", O_RDWR, 0);
    if (sbl < 0) return -102;

    int irc = sys_ioctl(sbl, IOCTL_SBL_DECRYPT, data);
    sys_close(sbl);
    if (irc < 0) return -103;

    p_memcpy(dec_key, &data[ENC_SEALEDKEY_LEN], DEC_SEALEDKEY_LEN);
    return 0;
}

static int copy_single_file(const char* src, const char* dst) {
    int in_fd = sys_open(src, O_RDONLY, 0);
    if (in_fd < 0) return -1;

    int out_fd = sys_open(dst, O_WRONLY | O_CREAT | O_TRUNC, 0666);
    if (out_fd < 0) {
        sys_close(in_fd);
        return -2;
    }

    uint8_t buf[16384];
    int rc = 0;
    for (;;) {
        int r = sys_read(in_fd, buf, sizeof(buf));
        if (r == 0) break;
        if (r < 0) { rc = -3; break; }

        int off = 0;
        while (off < r) {
            int w = sys_write(out_fd, buf + off, (size_t)(r - off));
            if (w <= 0) { rc = -4; break; }
            off += w;
        }
        if (rc != 0) break;
    }

    sys_close(out_fd);
    sys_close(in_fd);
    return rc;
}

static int copy_dir_recursive(const char* src_dir, const char* dst_dir, const char* final_out_dir, int* files_copied) {
    mkdir_recursive(dst_dir);

    int dfd = sys_open(src_dir, O_RDONLY, 0);
    if (dfd < 0) return -1;

    uint8_t dbuf[4096];
    for (;;) {
        int nread = sys_getdents(dfd, dbuf, sizeof(dbuf));
        if (nread <= 0) break;

        int bpos = 0;
        while (bpos < nread) {
            orbis_dirent_t* ent = (orbis_dirent_t*)(dbuf + bpos);
            if (ent->d_reclen == 0) break;

            if (p_strcmp(ent->d_name, ".") != 0 && p_strcmp(ent->d_name, "..") != 0) {
                char src_path[512];
                char dst_path[512];

                p_strcpy(src_path, src_dir, sizeof(src_path));
                size_t sl = p_strlen(src_path);
                if (sl > 0 && src_path[sl - 1] != '/') p_strcat(src_path, "/", sizeof(src_path));
                p_strcat(src_path, ent->d_name, sizeof(src_path));

                p_strcpy(dst_path, dst_dir, sizeof(dst_path));
                size_t dl = p_strlen(dst_path);
                if (dl > 0 && dst_path[dl - 1] != '/') p_strcat(dst_path, "/", sizeof(dst_path));
                p_strcat(dst_path, ent->d_name, sizeof(dst_path));

                bool is_dir = (ent->d_type == DT_DIR);
                if (ent->d_type != DT_DIR && ent->d_type != DT_REG) {
                    orbis_stat_t st;
                    p_memset(&st, 0, sizeof(st));
                    if (sys_stat(src_path, &st) == 0 && ((st.st_mode & S_IFMT) == S_IFDIR))
                        is_dir = true;
                }

                if (is_dir) {
                    int rc = copy_dir_recursive(src_path, dst_path, final_out_dir, files_copied);
                    if (rc != 0) {
                        sys_close(dfd);
                        return rc;
                    }
                } else {
                    int rc = copy_single_file(src_path, dst_path);
                    if (rc != 0) {
                        sys_close(dfd);
                        return rc;
                    }
                    (*files_copied)++;
                    write_status("COPYING", *files_copied, final_out_dir, "Copying decrypted save files...", 0);
                }
            }

            bpos += ent->d_reclen;
        }
    }

    sys_close(dfd);
    return 0;
}

void payload_main(void) {
    mkdir_recursive(BASE_DIR);

    p_sceKernelLoadStartModule =
        (int (*)(const char*, size_t, const void*, uint32_t, void*, void*))
        resolve_libkernel_sym("sceKernelLoadStartModule");
    p_sceKernelSendNotificationRequest =
        (int (*)(int32_t, orbis_notify_req_t*, size_t, int32_t))
        resolve_libkernel_sym("sceKernelSendNotificationRequest");

    write_status("INITIALIZING", 0, "", "Reading decryption job...", 0);

    char user_id[64], title_id[32], dir_name[128], out_dir[256];
    if (read_job_file(user_id, sizeof(user_id),
                      title_id, sizeof(title_id),
                      dir_name, sizeof(dir_name),
                      out_dir, sizeof(out_dir)) != 0) {
        notify_ps4("PS4 Save Decrypt: Missing or invalid .job.txt");
        write_status("ERROR", 0, "", "Missing or invalid /data/decryptedSaves/.job.txt", -1);
        return;
    }

    {
        char nmsg[256];
        p_strcpy(nmsg, "PS4 Save Viewer: Decrypting ", sizeof(nmsg));
        p_strcat(nmsg, title_id, sizeof(nmsg));
        p_strcat(nmsg, " (", sizeof(nmsg));
        p_strcat(nmsg, dir_name, sizeof(nmsg));
        p_strcat(nmsg, ")...", sizeof(nmsg));
        notify_ps4(nmsg);
    }

    write_status("DECRYPTING", 0, out_dir, "Initializing VSH save mount...", 0);

    /* Ensure privileges / libSceFsInternalForVsh */
    if (sys_getuid() != 0 || load_vsh_mount_libs() != 0) {
        try_elevate_vsh_cred();
        if (load_vsh_mount_libs() != 0) {
            notify_ps4("PS4 Save Decrypt Failed: Cannot load VSH mount module");
            write_status("ERROR", 0, out_dir, "Failed to load libSceFsInternalForVsh.sprx", -10);
            restore_cred_if_elevated();
            return;
        }
    }

    if (ensure_device_node("/dev/pfsctldev") != 0 ||
        ensure_device_node("/dev/lvdctl") != 0 ||
        ensure_device_node("/dev/sbl_srv") != 0) {
        notify_ps4("PS4 Save Decrypt Failed: Device node error");
        write_status("ERROR", 0, out_dir, "Failed to initialize /dev device nodes", -11);
        restore_cred_if_elevated();
        return;
    }

    char key_path[512];
    p_strcpy(key_path, "/user/home/", sizeof(key_path));
    p_strcat(key_path, user_id, sizeof(key_path));
    p_strcat(key_path, "/savedata/", sizeof(key_path));
    p_strcat(key_path, title_id, sizeof(key_path));
    p_strcat(key_path, "/", sizeof(key_path));
    p_strcat(key_path, dir_name, sizeof(key_path));
    p_strcat(key_path, ".bin", sizeof(key_path));

    char vol_path[512];
    p_strcpy(vol_path, "/user/home/", sizeof(vol_path));
    p_strcat(vol_path, user_id, sizeof(vol_path));
    p_strcat(vol_path, "/savedata/", sizeof(vol_path));
    p_strcat(vol_path, title_id, sizeof(vol_path));
    p_strcat(vol_path, "/sdimg_", sizeof(vol_path));
    p_strcat(vol_path, dir_name, sizeof(vol_path));
    if (!file_exists(vol_path)) {
        p_strcpy(vol_path, "/user/home/", sizeof(vol_path));
        p_strcat(vol_path, user_id, sizeof(vol_path));
        p_strcat(vol_path, "/savedata/", sizeof(vol_path));
        p_strcat(vol_path, title_id, sizeof(vol_path));
        p_strcat(vol_path, "/", sizeof(vol_path));
        p_strcat(vol_path, dir_name, sizeof(vol_path));
    }

    if (!file_exists(key_path) || !file_exists(vol_path)) {
        notify_ps4("PS4 Save Decrypt Failed: Save container not found on HDD");
        write_status("ERROR", 0, out_dir, "Sealed key .bin or sdimg container not found on PS4 HDD", -12);
        restore_cred_if_elevated();
        return;
    }

    uint8_t dec_key[DEC_SEALEDKEY_LEN];
    int krc = decrypt_sealed_key_file(key_path, dec_key);
    if (krc != 0) {
        try_elevate_vsh_cred();
        krc = decrypt_sealed_key_file(key_path, dec_key);
    }
    if (krc != 0) {
        char emsg[256];
        p_strcpy(emsg, "Sealed key decryption failed (", sizeof(emsg));
        append_int(emsg, sizeof(emsg), krc);
        p_strcat(emsg, ")", sizeof(emsg));
        notify_ps4(emsg);
        write_status("ERROR", 0, out_dir, emsg, krc);
        restore_cred_if_elevated();
        return;
    }

    char mount_dir[256];
    p_strcpy(mount_dir, MNT_BASE "/", sizeof(mount_dir));
    p_strcat(mount_dir, dir_name, sizeof(mount_dir));
    mkdir_recursive(mount_dir);
    mkdir_recursive(out_dir);

    mount_savedata_opt_t mopt;
    p_memset(&mopt, 0, sizeof(mopt));
    p_sceFsInitMountSaveDataOpt(&mopt);
    mopt.readOnly = true;
    mopt.budgetid = "system";

    int mrc = p_sceFsMountSaveData(&mopt, vol_path, mount_dir, dec_key);
    if (mrc < 0 && !g_cred_elevated) {
        /* Retry after elevating VSH sonyCred/sceProcType via libjbc */
        try_elevate_vsh_cred();
        load_vsh_mount_libs();
        p_memset(&mopt, 0, sizeof(mopt));
        p_sceFsInitMountSaveDataOpt(&mopt);
        mopt.readOnly = true;
        mopt.budgetid = "system";
        mrc = p_sceFsMountSaveData(&mopt, vol_path, mount_dir, dec_key);
    }

    if (mrc < 0) {
        umount_savedata_opt_t uopt;
        p_memset(&uopt, 0, sizeof(uopt));
        p_sceFsInitUmountSaveDataOpt(&uopt);
        p_sceFsUmountSaveData(&uopt, mount_dir, 0, true);
        sys_rmdir(mount_dir);

        char emsg[256];
        p_strcpy(emsg, "Save mount failed (", sizeof(emsg));
        append_hex32(emsg, sizeof(emsg), (uint32_t)mrc);
        p_strcat(emsg, ")", sizeof(emsg));
        notify_ps4(emsg);
        write_status("ERROR", 0, out_dir, emsg, mrc);
        restore_cred_if_elevated();
        return;
    }

    notify_ps4("Save mounted! Copying decrypted files...");
    write_status("COPYING", 0, out_dir, "Copying decrypted save files...", 0);

    int copied = 0;
    int crc = copy_dir_recursive(mount_dir, out_dir, out_dir, &copied);

    umount_savedata_opt_t uopt;
    p_memset(&uopt, 0, sizeof(uopt));
    p_sceFsInitUmountSaveDataOpt(&uopt);
    p_sceFsUmountSaveData(&uopt, mount_dir, 0, false);
    sys_rmdir(mount_dir);
    sys_rmdir(MNT_BASE);

    if (crc != 0) {
        char emsg[256];
        p_strcpy(emsg, "Failed copying decrypted files (", sizeof(emsg));
        append_int(emsg, sizeof(emsg), crc);
        p_strcat(emsg, ")", sizeof(emsg));
        notify_ps4(emsg);
        write_status("ERROR", copied, out_dir, emsg, crc);
        restore_cred_if_elevated();
        return;
    }

    char done_msg[256];
    p_strcpy(done_msg, "Decryption Complete! ", sizeof(done_msg));
    append_int(done_msg, sizeof(done_msg), copied);
    p_strcat(done_msg, " file(s) copied -> ", sizeof(done_msg));
    p_strcat(done_msg, title_id, sizeof(done_msg));
    p_strcat(done_msg, "_", sizeof(done_msg));
    p_strcat(done_msg, dir_name, sizeof(done_msg));

    notify_ps4(done_msg);
    write_status("COMPLETE", copied, out_dir, done_msg, 0);
    restore_cred_if_elevated();
}
