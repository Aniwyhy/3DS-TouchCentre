#pragma once

#include <3ds.h>
#include <stdbool.h>
#include <stddef.h>

#define TC_PORT 41830
#define TC_HOST_MAX 64
#define TC_NAME_MAX 64
#define TC_LINE_MAX 256

typedef struct {
    int fd;
    bool connecting;
    unsigned int address; /* Network byte order, used while connecting. */
    unsigned short port;
    char in[2048];
    size_t inLen;
    char out[4096];
    size_t outLen;
} Connection;

bool netInit(void);
void netExit(void);

/* LAN discovery. */
int discoveryOpen(void);
void discoverySend(int fd);
bool discoveryReceive(int fd, char *host, size_t hostSize, int *port);
void discoveryClose(int *fd);

/* Line-based TCP connection, non-blocking once established. */
void connReset(Connection *c);
bool connOpen(Connection *c, const char *host, int port);
/* 1 = connected, 0 = still trying, -1 = failed. */
int connPoll(Connection *c);
void connClose(Connection *c);
bool connSend(Connection *c, const char *fmt, ...) __attribute__((format(printf, 2, 3)));
/* Flushes queued output and reads input. Returns false once the link is dead. */
bool connPump(Connection *c);
bool connReadLine(Connection *c, char *line, size_t size);
