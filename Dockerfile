# Each tool is pinned to the latest version as of 2026-12-15: the image by digest, downloads by SHA-256 written here (not read from the
# same release), the CRT and SDK by version. Not pinned: lld from apt.llvm.org, which keeps only the latest build of each major version
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    NUGET_PACKAGES=/nuget

# lld-link for linking NativeAOT for win-x64 from Linux (LLVM 23 series from apt.llvm.org)
ARG LLVM_MAJOR=23
RUN apt-get update && apt-get install -y --no-install-recommends gnupg \
 && curl -fsSL https://apt.llvm.org/llvm-snapshot.gpg.key | gpg --dearmor -o /usr/share/keyrings/llvm.gpg \
 && echo "deb [signed-by=/usr/share/keyrings/llvm.gpg] https://apt.llvm.org/noble/ llvm-toolchain-noble-${LLVM_MAJOR} main" > /etc/apt/sources.list.d/llvm.list \
 && apt-get update && apt-get install -y --no-install-recommends lld-${LLVM_MAJOR} \
 && ln -sf /usr/bin/lld-link-${LLVM_MAJOR} /usr/local/bin/lld-link \
 && rm -rf /var/lib/apt/lists/*

# Authenticode signing for uiAccess verification (official osslsigncode release)
ARG OSSLSIGNCODE_VERSION=2.16
ARG OSSLSIGNCODE_SHA256=109c711ac07fc2ce1e3756d6247d92bbf23e55c4aa809a4b34cca3c4f2913fc6
RUN cd /tmp \
 && curl -fsSLO https://github.com/mtrojnar/osslsigncode/releases/download/${OSSLSIGNCODE_VERSION}/osslsigncode-${OSSLSIGNCODE_VERSION}-linux-amd64.tar.gz \
 && echo "${OSSLSIGNCODE_SHA256}  osslsigncode-${OSSLSIGNCODE_VERSION}-linux-amd64.tar.gz" | sha256sum -c - \
 && mkdir osc && tar -xzf osslsigncode-*-linux-amd64.tar.gz -C osc \
 && install -m 755 "$(find osc -type f -name osslsigncode | head -1)" /usr/local/bin/osslsigncode \
 && rm -rf /tmp/osc /tmp/osslsigncode-*

# MSVC CRT / Windows SDK libraries (xwin; fetched after agreeing to Microsoft's license)
ARG XWIN_VERSION=0.10.0
ARG XWIN_SHA256=d870eb4b2f390878af6da1ccd3cf321d22fcb72720984853b4be732ae597fc88
ARG CRT_VERSION=14.44.17.14
ARG SDK_VERSION=10.0.26100
RUN curl -fsSL -o /tmp/xwin.tgz https://github.com/Jake-Shadle/xwin/releases/download/${XWIN_VERSION}/xwin-${XWIN_VERSION}-x86_64-unknown-linux-musl.tar.gz \
 && echo "${XWIN_SHA256}  /tmp/xwin.tgz" | sha256sum -c - \
 && tar -xzf /tmp/xwin.tgz -C /tmp && mv /tmp/xwin-*/xwin /usr/local/bin/ && rm -rf /tmp/xwin* \
 && xwin --accept-license --arch x86_64 --crt-version ${CRT_VERSION} --sdk-version ${SDK_VERSION} splat --output /xwin && rm -rf .xwin-cache

RUN mkdir -p /nuget && chmod 1777 /nuget
WORKDIR /src
