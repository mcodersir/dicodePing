FROM --platform=$BUILDPLATFORM golang:1.27.3-alpine@sha256:fa3d596898d9f126af7c01d14ee7597bab3f39cccf392ef36b69fe77cd681f18 AS build
ARG TARGETARCH
ARG DICODE_ROUTER_VERSION=5.1.96
RUN apk add --no-cache git
WORKDIR /fox
COPY apps/fox-helper/ .
RUN CGO_ENABLED=0 GOOS=linux GOARCH="$TARGETARCH" go build -mod=readonly -trimpath -ldflags="-s -w -X main.version=$DICODE_ROUTER_VERSION" -o /out/dicode-fox .
WORKDIR /sing-box
RUN git init && git fetch --depth 1 https://github.com/SagerNet/sing-box.git dd41fd809165ededc39f55d8017713cc7a223b30 \
    && git checkout --detach FETCH_HEAD \
    && test "$(git rev-parse HEAD)" = dd41fd809165ededc39f55d8017713cc7a223b30 \
    && CGO_ENABLED=0 GOOS=linux GOARCH="$TARGETARCH" go build -mod=readonly -trimpath \
    -ldflags='-s -w -X github.com/sagernet/sing-box/constant.Version=1.14.11' \
    -o /out/sing-box ./cmd/sing-box

FROM python:3.14-alpine@sha256:9d944bbbe74e157fd2489f44c5217fdf29c5edde90a11f1a99626570ae0ce193
RUN apk add --no-cache ca-certificates
COPY --from=build /out/ /usr/local/bin/
COPY apps/router/dicode-router.py /usr/local/bin/dicode-router
COPY LICENSE licenses/LICENSE-sing-box apps/fox-helper/LICENSE-ArmanVPN.txt apps/fox-helper/LICENSE-FoxyVPN.txt /usr/share/licenses/dicodeping/
RUN chmod 755 /usr/local/bin/dicode-router
VOLUME ["/data"]
EXPOSE 10810 10812
ENTRYPOINT ["/usr/local/bin/dicode-router", "run"]
