#define _GNU_SOURCE
#include "protect_client.h"

#include <errno.h>
#include <stddef.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <sys/un.h>
#include <unistd.h>

enum { REQUEST = 0x41, PROTECTED = 0x43 };
static const char prefix[] = "dicode-fox-protect-";

static int unconnected_ip_socket(int fd) {
    struct sockaddr_storage addr;
    socklen_t len = sizeof(addr);
    if (fd < 0 || getsockname(fd, (struct sockaddr *)&addr, &len) != 0 ||
        (addr.ss_family != AF_INET && addr.ss_family != AF_INET6)) return 0;
    len = sizeof(addr);
    return getpeername(fd, (struct sockaddr *)&addr, &len) != 0 && errno == ENOTCONN;
}

int fox_protect_gateway_fd(const char *broker_name, pid_t broker_pid, int gateway_fd) {
    struct sockaddr_un addr = {.sun_family = AF_UNIX};
    if (broker_pid <= 0 || broker_name == NULL ||
        strncmp(broker_name, prefix, sizeof(prefix)-1) != 0 || !unconnected_ip_socket(gateway_fd)) return 0;
    size_t name_len = strnlen(broker_name, sizeof(addr.sun_path));
    if (name_len != sizeof(prefix)-1+36 || name_len >= sizeof(addr.sun_path)) return 0;
    memcpy(addr.sun_path + 1, broker_name, name_len);

    int control = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
    if (control < 0) return 0;
    int success = 0;
    const struct timeval timeout = {.tv_sec = 1};
    if (setsockopt(control, SOL_SOCKET, SO_RCVTIMEO, &timeout, sizeof(timeout)) != 0 ||
        setsockopt(control, SOL_SOCKET, SO_SNDTIMEO, &timeout, sizeof(timeout)) != 0 ||
        connect(control, (struct sockaddr *)&addr,
                (socklen_t)(offsetof(struct sockaddr_un, sun_path)+1+name_len)) != 0) goto out;
    struct ucred owner;
    socklen_t owner_len = sizeof(owner);
    if (getsockopt(control,SOL_SOCKET,SO_PEERCRED,&owner,&owner_len) != 0 ||
        owner_len != sizeof(owner) || owner.pid != broker_pid || owner.uid != getuid()) goto out;

    unsigned char request = REQUEST;
    struct iovec payload = {&request, 1};
    union { struct cmsghdr align; unsigned char data[CMSG_SPACE(sizeof(int))]; } rights = {0};
    struct msghdr message = {.msg_iov=&payload,.msg_iovlen=1,
                             .msg_control=rights.data,.msg_controllen=sizeof(rights.data)};
    struct cmsghdr *header = CMSG_FIRSTHDR(&message);
    if (header == NULL) goto out;
    header->cmsg_level=SOL_SOCKET;
    header->cmsg_type=SCM_RIGHTS;
    header->cmsg_len=CMSG_LEN(sizeof(int));
    memcpy(CMSG_DATA(header), &gateway_fd, sizeof(gateway_fd));
    if (sendmsg(control,&message,MSG_NOSIGNAL) != 1) goto out;
    unsigned char reply = 0;
    success = recv(control,&reply,1,0) == 1 && reply == PROTECTED;
out:
    close(control);
    return success;
}
