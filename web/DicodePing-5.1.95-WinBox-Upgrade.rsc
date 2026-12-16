# In-place DicodePing RouterOS container upgrade to 5.1.95 (preserves dicode-fox-data login & custom routes).
{
    :local storage "disk1"
    :local architecture [/system/resource/get architecture-name]
    :if (($architecture != "arm64") && ($architecture != "x86_64") && ($architecture != "x86")) do={
        :error "Unsupported RouterOS architecture for DicodePing."
    }
    :local imageArch "x86_64"
    :if ($architecture = "arm64") do={ :set imageArch "arm64" }
    :local archive ($storage . "/DicodePing-5.1.95-routeros-" . $imageArch . ".tar")
    :if ([:len [/file/find where name=$archive]] != 1) do={
        :error ("Upload the 5.1.95 TAR to Files at " . $archive . " first.")
    }

    :local mark "dicodeping-510"
    :local veth "dicode-fox-veth"
    :local mountName "dicode-fox-data"
    :if ([:len [/interface/find where name=$veth]] != 1) do={
        :error "Existing dicode-fox-veth interface not found; use DicodePing-5.1.95-WinBox.rsc for a fresh install."
    }

    :local existing [/container/find where interface=$veth]
    :foreach cid in=$existing do={
        :do { /container/stop $cid } on-error={}
        :delay 3s
        /container/remove $cid
    }
    :delay 2s

    # Ensure clock stays synced for SSL validation.
    :do { /system/ntp/client/set enabled=yes } on-error={}

    /container/add file=$archive interface=$veth root-dir=($storage . "/dicode-fox-root") mountlists=$mountName logging=yes start-on-boot=yes comment=$mark
    :put "Extracting 5.1.95 image... Your login and route settings in dicode-fox-data were preserved. Run 'dicode-router doctor' inside shell after start."
}
