#include "net.h"

#include <arpa/inet.h>
#include <errno.h>
#include <fcntl.h>
#include <malloc.h>
#include <netinet/in.h>
#include <netinet/tcp.h>
#include <poll.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <unistd.h>

#define SOC_ALIGN 0x1000
#define SOC_BUFFER_SIZE 0x100000

static u32 *socBuffer;

bool netInit(void)
{
    socBuffer = (u32 *)memalign(SOC_ALIGN, SOC_BUFFER_SIZE);
    if (!socBuffer) return false;
    if (R_FAILED(socInit(socBuffer, SOC_BUFFER_SIZE))) {
        free(socBuffer);
        socBuffer = NULL;
        return false;
    }
    return true;
}

void netExit(void)
{
    if (!socBuffer) return;
    socExit();
    free(socBuffer);
    socBuffer = NULL;
}

static bool setNonBlocking(int fd)
{
    int flags = fcntl(fd, F_GETFL, 0);
    return flags >= 0 && fcntl(fd, F_SETFL, flags | O_NONBLOCK) >= 0;
}

int discoveryOpen(void)
{
    int fd = socket(AF_INET, SOCK_DGRAM, 0);
    if (fd < 0) return -1;
    int yes = 1;
    /* Not supported by every firmware; the directed broadcast still works. */
    setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &yes, sizeof(yes));
    if (!setNonBlocking(fd)) {
        close(fd);
        return -1;
    }
    return fd;
}

void discoverySend(int fd)
{
    static const char query[] = "3DSTC?1";
    struct sockaddr_in addr;
    memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons(TC_PORT);

    struct in_addr ip, mask, broadcast;
    if (SOCU_GetIPInfo(&ip, &mask, &broadcast) == 0) {
        addr.sin_addr = broadcast;
        sendto(fd, query, sizeof(query) - 1, 0, (struct sockaddr *)&addr, sizeof(addr));
    }
    addr.sin_addr.s_addr = INADDR_BROADCAST;
    sendto(fd, query, sizeof(query) - 1, 0, (struct sockaddr *)&addr, sizeof(addr));
}

bool discoveryReceive(int fd, char *host, size_t hostSize, int *port)
{
    char data[128];
    struct sockaddr_in from;
    socklen_t fromLen = sizeof(from);
    ssize_t n = recvfrom(fd, data, sizeof(data) - 1, 0, (struct sockaddr *)&from, &fromLen);
    if (n <= 0) return false;
    data[n] = '\0';

    int tcpPort = 0;
    if (sscanf(data, "3DSTC!1 %d", &tcpPort) != 1 || tcpPort <= 0 || tcpPort > 65535) return false;
    snprintf(host, hostSize, "%s", inet_ntoa(from.sin_addr));
    *port = tcpPort;
    return true;
}

void discoveryClose(int *fd)
{
    if (*fd >= 0) close(*fd);
    *fd = -1;
}

void connReset(Connection *c)
{
    c->fd = -1;
    c->connecting = false;
    c->inLen = 0;
    c->outLen = 0;
}

bool connOpen(Connection *c, const char *host, int port)
{
    connReset(c);
    struct sockaddr_in addr;
    memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons(port);
    if (!inet_aton(host, &addr.sin_addr)) return false;

    c->fd = socket(AF_INET, SOCK_STREAM, 0);
    if (c->fd < 0) return false;
    int yes = 1;
    setsockopt(c->fd, IPPROTO_TCP, TCP_NODELAY, &yes, sizeof(yes));
    if (!setNonBlocking(c->fd)) {
        connClose(c);
        return false;
    }
    if (connect(c->fd, (struct sockaddr *)&addr, sizeof(addr)) < 0 && errno != EINPROGRESS) {
        connClose(c);
        return false;
    }
    c->connecting = true;
    return true;
}

int connPoll(Connection *c)
{
    if (c->fd < 0) return -1;
    if (!c->connecting) return 1;

    struct pollfd p = { .fd = c->fd, .events = POLLOUT, .revents = 0 };
    int r = poll(&p, 1, 0);
    if (r < 0) return -1;
    if (r == 0) return 0;
    if (p.revents & (POLLERR | POLLHUP)) return -1;

    int error = 0;
    socklen_t len = sizeof(error);
    if (getsockopt(c->fd, SOL_SOCKET, SO_ERROR, &error, &len) == 0 && error != 0) return -1;
    c->connecting = false;
    return 1;
}

void connClose(Connection *c)
{
    if (c->fd >= 0) close(c->fd);
    connReset(c);
}

bool connSend(Connection *c, const char *fmt, ...)
{
    if (c->fd < 0) return false;
    char line[TC_LINE_MAX];
    va_list args;
    va_start(args, fmt);
    int n = vsnprintf(line, sizeof(line) - 1, fmt, args);
    va_end(args);
    if (n < 0 || n >= (int)sizeof(line) - 1) return false;
    line[n++] = '\n';
    if (c->outLen + n > sizeof(c->out)) return false;
    memcpy(c->out + c->outLen, line, n);
    c->outLen += n;
    return true;
}

bool connPump(Connection *c)
{
    if (c->fd < 0) return false;

    if (c->outLen > 0) {
        ssize_t sent = send(c->fd, c->out, c->outLen, 0);
        if (sent > 0) {
            c->outLen -= sent;
            memmove(c->out, c->out + sent, c->outLen);
        } else if (sent < 0 && errno != EWOULDBLOCK && errno != EAGAIN) {
            return false;
        }
        /* A queue this full means the computer stopped listening. */
        if (c->outLen > sizeof(c->out) - TC_LINE_MAX) return false;
    }

    if (c->inLen < sizeof(c->in)) {
        ssize_t got = recv(c->fd, c->in + c->inLen, sizeof(c->in) - c->inLen, 0);
        if (got > 0) {
            c->inLen += got;
        } else if (got == 0) {
            /* Keep going while buffered lines (such as DENY) are unread. */
            return memchr(c->in, '\n', c->inLen) != NULL;
        } else if (errno != EWOULDBLOCK && errno != EAGAIN) {
            return false;
        }
    }
    return true;
}

bool connReadLine(Connection *c, char *line, size_t size)
{
    char *end = memchr(c->in, '\n', c->inLen);
    if (!end) {
        if (c->inLen == sizeof(c->in)) c->inLen = 0; /* Oversized junk. */
        return false;
    }
    size_t len = end - c->in;
    size_t copy = len < size - 1 ? len : size - 1;
    memcpy(line, c->in, copy);
    line[copy] = '\0';
    c->inLen -= len + 1;
    memmove(c->in, end + 1, c->inLen);
    return true;
}
