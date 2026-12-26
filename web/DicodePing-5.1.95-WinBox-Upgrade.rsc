# In-place DicodePing RouterOS container upgrade to 5.1.95 (preserves dicode-fox-data login & custom routes).
{
    # Optional override; otherwise locate the uploaded TAR on a mounted disk.
    :local storage ""
    :local architecture [/system/resource/get architecture-name]
    :if (($architecture != "arm64") && ($architecture != "x86_64") ) do={
        :error "Unsupported RouterOS architecture for DicodePing."
    }
    :local imageArch "x86_64"
    :if ($architecture = "arm64") do={ :set imageArch "arm64" }
    :local archiveName ("DicodePing-5.1.95-routeros-" . $imageArch . ".tar")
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
    :local veth "dicode-fox-veth"
    :local mountName "dicode-fox-data"
    :if ([:len [/interface/find where name=$veth]] != 1) do={
        :error "Existing dicode-fox-veth interface not found; use DicodePing-5.1.95-WinBox.rsc for a fresh install."
    }

    :if ([:len [/system/package/find where name="container" and disabled=no]] != 1) do={
        :error "Install the matching RouterOS Container package before upgrading."
    }
    :if ([/system/device-mode/get container] != true) do={
        :error "Enable container in Device Mode before upgrading."
    }
    :if (([:len [/ip/dns/get servers]] = 0) && ([:len [/ip/dns/get dynamic-servers]] = 0)) do={
        :error "No DNS servers are configured. Set working DNS in IP > DNS or enable WAN DHCP DNS, then retry."
    }
    :if ([:len [/container/mounts/find where list=$mountName and dst="/data"]] != 1) do={
        :error "Existing /data mount is missing or ambiguous; stop and back up the gateway before upgrading."
    }
    :local dataMount [:pick [/container/mounts/find where list=$mountName and dst="/data"] 0]
    :local dataSource [/container/mounts/get $dataMount src]
    :local dataFileName $dataSource
    :if ([:pick $dataFileName 0 1] = "/") do={
        :set dataFileName [:pick $dataFileName 1 [:len $dataFileName]]
    }
    :if ([:len [/file/find where name=$dataFileName and type="directory"]] != 1) do={
        :error "Existing /data directory cannot be verified; no container changed."
    }
    :local newRoot ($storage . "/dicode-fox-root-5.1.95-next")
    :if ([:len [/file/find where name=$newRoot]] != 0) do={
        :error "New isolated root already exists; preserve the old root and choose a new empty directory."
    }
    :local existing [/container/find where interface=$veth]
    :if ([:len $existing] != 1) do={
        :error "Expected exactly one existing gateway container; no container changed."
    }
    :foreach cid in=$existing do={
        :do { /container/stop $cid } on-error={}
        :for attempt from=1 to=30 do={
            :if ([:len [/container/find where interface=$veth and stopped=yes]] != 1) do={ :delay 1s }
        }
        :if ([:len [/container/find where interface=$veth and stopped=yes]] != 1) do={
            :error "Original gateway did not stop safely; it was not removed."
        }
        /container/remove $cid
    }
    :for attempt from=1 to=30 do={
        :if ([:len [/container/find where interface=$veth]] != 0) do={ :delay 1s }
    }
    :if ([:len [/container/find where interface=$veth]] != 0) do={
        :error "Original gateway removal is still pending. Existing data mount was not changed; check container list before retry."
    }

    # Ensure clock stays synced for SSL validation.
    :do { /system/ntp/client/set enabled=yes } on-error={}

    /container/add file=$archive interface=$veth root-dir=$newRoot mountlists=$mountName logging=yes start-on-boot=yes comment=$mark
    :put ("Data mount preserved at " . $dataSource)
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
    :put "Gateway started. Your login and route settings in dicode-fox-data were preserved. Run 'dicode-router doctor' inside shell after start."
}
