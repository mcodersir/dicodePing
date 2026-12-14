# Current stable RouterOS 7 with the matching Container package and Device Mode enabled.
# Edit these four settings to match this router, then use WinBox Safe Mode.
{
    :local storage "disk1"
    :local wanList "WAN"
    :local lanInterface "bridge"
    :local lanSubnet "192.168.88.0/24"
    :local architecture [/system/resource/get architecture-name]

    :if (($architecture != "arm64") && ($architecture != "x86_64") && ($architecture != "x86")) do={
        :error "A DicodePing image is required for arm64 or x86_64."
    }
    :if ([:len [/interface/list/find where name=$wanList]] != 1) do={
        :error "Set wanList at the top of the file."
    }
    :if ([:len [/interface/find where name=$lanInterface]] != 1) do={
        :error "Set lanInterface at the top of the file."
    }
    :if ([:len [/system/package/find where name="container" and disabled=no]] != 1) do={
        :error "Upload and install the matching RouterOS Container package first."
    }
    :if ([/system/device-mode/get container] != true) do={
        :error "Enable container in Device Mode, then confirm at the router and reboot."
    }

    :local imageArch "x86_64"
    :if ($architecture = "arm64") do={ :set imageArch "arm64" }
    :local archive ($storage . "/DicodePing-5.1.93-routeros-" . $imageArch . ".tar")
    :if ([:len [/file/find where name=$archive]] != 1) do={
        :error ("Upload the TAR to Files at " . $archive)
    }

    :local mark "dicodeping-510"
    :local bridge "dicode-fox-bridge"
    :local veth "dicode-fox-veth"
    :local mountName "dicode-fox-data"
    :local proxy "172.30.91.2"
    :if (([:len [/interface/find where name=$bridge]] > 0) || ([:len [/interface/find where name=$veth]] > 0) || ([:len [/ip/firewall/filter/find where comment=$mark]] > 0) || ([:len [/ip/firewall/nat/find where comment=$mark]] > 0)) do={
        :error "DicodePing interface or rules already exist. Use DicodePing-5.1.93-WinBox-Upgrade.rsc to upgrade without losing data."
    }
    :if ([:len [/ip/address/find where network="172.30.91.0"]] > 0) do={
        :error "172.30.91.0/24 is already in use locally. Use an unused subnet."
    }

    # Ensure accurate clock for SSL/TLS inside the container.
    :do { /system/ntp/client/set enabled=yes } on-error={}

    /interface/bridge/add name=$bridge comment=$mark
    /ip/address/add address=172.30.91.1/24 interface=$bridge comment=$mark
    /interface/veth/add name=$veth address=172.30.91.2/24 gateway=172.30.91.1 comment=$mark
    /interface/bridge/port/add bridge=$bridge interface=$veth
    /ip/firewall/nat/add chain=srcnat src-address=172.30.91.0/24 out-interface-list=$wanList action=masquerade comment=$mark

    :local rules [/ip/firewall/filter/find]
    :if ([:len $rules] > 0) do={
        :local first [:pick $rules 0]
        /ip/firewall/filter/add chain=forward dst-address=$proxy protocol=tcp dst-port=10810,10812 action=drop comment=$mark place-before=$first
        :local deny [:pick [/ip/firewall/filter/find where comment=$mark] 0]
        /ip/firewall/filter/add chain=forward in-interface=$lanInterface src-address=$lanSubnet dst-address=$proxy protocol=tcp dst-port=10810,10812 action=accept comment=$mark place-before=$deny
    } else={
        /ip/firewall/filter/add chain=forward in-interface=$lanInterface src-address=$lanSubnet dst-address=$proxy protocol=tcp dst-port=10810,10812 action=accept comment=$mark
        /ip/firewall/filter/add chain=forward dst-address=$proxy protocol=tcp dst-port=10810,10812 action=drop comment=$mark
    }
    # Optional PPPoE/lower-MTU MSS clamp for clean SSL handshakes (disabled by default; enable in Firewall/Mangle if needed):
    :do {
        /ip/firewall/mangle/add chain=forward out-interface-list=$wanList protocol=tcp tcp-flags=syn tcp-mss=1361-65535 action=change-mss new-mss=1360 passthrough=yes disabled=yes comment=($mark . "-mss")
    } on-error={}

    /container/mounts/add list=$mountName src=($storage . "/dicode-fox-data") dst=/data
    /container/add file=$archive interface=$veth root-dir=($storage . "/dicode-fox-root") mountlists=$mountName logging=yes start-on-boot=no comment=$mark
    :put "Wait until container stops extracting, start it, then run 'dicode-router login' (and 'dicode-router route' / 'dicode-router tune' to configure routing)."
}
