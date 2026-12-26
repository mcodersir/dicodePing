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
    :if ([:len [/container/mounts/find where list=$mountName and dst="/data"]] != 1) do={
        :error "Existing /data mount is missing or ambiguous; stop and back up the gateway before upgrading."
    }
    :local dataMount [:pick [/container/mounts/find where list=$mountName and dst="/data"] 0]
    :local dataSource [/container/mounts/get $dataMount src]
    :if ([:len [/file/find where name=$dataSource and type="directory"]] != 1) do={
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
            :if ([/container/get $cid status] != "stopped") do={ :delay 1s }
        }
        :if ([/container/get $cid status] != "stopped") do={
            :error "Original gateway did not stop safely; it was not removed."
        }
        /container/remove $cid
    }
    :delay 2s

    # Ensure clock stays synced for SSL validation.
    :do { /system/ntp/client/set enabled=yes } on-error={}

    /container/add file=$archive interface=$veth root-dir=$newRoot mountlists=$mountName logging=yes start-on-boot=yes comment=$mark
    :put ("Data mount preserved at " . $dataSource)
    :local newContainer [:pick [/container/find where interface=$veth] 0]
    :for attempt from=1 to=90 do={
        :if ([/container/get $newContainer status] = "extracting") do={ :delay 2s }
    }
    :if ([/container/get $newContainer status] = "stopped") do={
        /container/start $newContainer
    }
    :if ([/container/get $newContainer status] = "extracting") do={
        :put "Extraction still in progress. Start once it is stopped; start-on-boot is enabled."
    }
    :put "Extracting 5.1.95 image... Your login and route settings in dicode-fox-data were preserved. Run 'dicode-router doctor' inside shell after start."
}
