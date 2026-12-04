#ifndef DICODE_FOX_PROTECT_CLIENT_H
#define DICODE_FOX_PROTECT_CLIENT_H
#include <sys/types.h>

/* Call on a new, unconnected socket before connecting or binding it. The
 * caller owns the fd and must close it and abort the route on any failure. */
int fox_protect_gateway_fd(const char *broker_name, pid_t broker_pid, int gateway_fd);
#endif
