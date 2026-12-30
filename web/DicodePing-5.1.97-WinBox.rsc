# Current stable RouterOS 7 with the matching Container package and Device Mode enabled.
# Edit these four settings to match this router, then use WinBox Safe Mode.
{
    # Optional override; otherwise locate the uploaded TAR on a mounted disk.
    :local storage ""
    :local wanList "WAN"
    :local lanInterface "bridge"
    :local lanSubnet "192.168.88.0/24"
    :local architecture [/system/resource/get architecture-name]

    :if (($architecture != "arm64") && ($architecture != "x86_64") ) do={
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
    :if (([:len [/ip/dns/get servers]] = 0) && ([:len [/ip/dns/get dynamic-servers]] = 0)) do={
        :error "No DNS servers are configured. Set working DNS in IP > DNS or enable WAN DHCP DNS, then retry."
    }

    :local imageArch "x86_64"
    :if ($architecture = "arm64") do={ :set imageArch "arm64" }
    :local archiveName ("DicodePing-5.1.97-routeros-" . $imageArch . ".tar")
    :if ($storage = "") do={
        :local matches 0
        :foreach diskId in=[/file/find where type="disk"] do={
            :local candidate [/file/get $diskId name]
            :if ([:len [/file/find where name=($candidate . "/" . $archiveName)]] = 1) do={
                :set storage $candidate
                :set matches ($matches + 1)
            }
        }
        :if ($matches != 1) do={
            :error "Upload the matching TAR to exactly one mounted disk in Files, or set storage to its disk name."
        }
    }
    :if ([:len [/file/find where name=$storage and type="disk"]] != 1) do={
        :error "Storage is not a mounted disk. Check Files and set storage to the actual disk name."
    }
    :local archive ($storage . "/" . $archiveName)
    :if ([:len [/file/find where name=$archive]] != 1) do={
        :error ("Upload the TAR to Files at " . $archive)
    }

    :local mark "dicodeping-510"
    :local bridge "dicode-fox-bridge"
    :local veth "dicode-fox-veth"
    :local mountName "dicode-fox-data"
    :local proxy "172.30.91.2"
    :if (([:len [/interface/find where name=$bridge]] > 0) || ([:len [/interface/find where name=$veth]] > 0) || ([:len [/ip/firewall/filter/find where comment=$mark]] > 0) || ([:len [/ip/firewall/nat/find where comment=$mark]] > 0)) do={
        :error "DicodePing interface or rules already exist. Use DicodePing-5.1.97-WinBox-Upgrade.rsc to upgrade without losing data."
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
    /container/add file=$archive interface=$veth root-dir=($storage . "/dicode-fox-root") mountlists=$mountName logging=yes start-on-boot=yes comment=$mark
    :for attempt from=1 to=90 do={
        :if (([:len [/container/find where interface=$veth and stopped=yes]] = 0) && ([:len [/container/find where interface=$veth and running=yes]] = 0)) do={ :delay 2s }
    }
    :local stoppedContainers [/container/find where interface=$veth and stopped=yes]
    :if ([:len $stoppedContainers] = 1) do={
        /container/start [:pick $stoppedContainers 0]
    }
    :for attempt from=1 to=15 do={
        :if ([:len [/container/find where interface=$veth and running=yes]] = 0) do={ :delay 1s }
    }
    :if ([:len [/container/find where interface=$veth and running=yes]] != 1) do={
        :error "Gateway did not reach running state. Check /container/print and /log/print; start-on-boot is enabled."
    }
    :put "Gateway started. Run 'dicode-router login' (and 'dicode-router route' / 'dicode-router tune' to configure routing)."
}
