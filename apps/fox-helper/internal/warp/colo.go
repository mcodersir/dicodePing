package warp

import "strings"

// Colo is a Cloudflare data center: its city, for people, and its country,
// for choosing a Mozilla location near where WARP's traffic leaves.
type Colo struct {
	City    string
	Country string
}

// colos are the data centers WARP's traffic is known to leave from, by
// the airport code Cloudflare names them with: Europe and its neighbours
// first, where WARP's exits for Iran and the region are, then the larger
// ones elsewhere.
var colos = map[string]Colo{
	"FRA": {"Frankfurt", "DE"}, "MUC": {"Munich", "DE"}, "DUS": {"Düsseldorf", "DE"},
	"HAM": {"Hamburg", "DE"}, "BER": {"Berlin", "DE"}, "TXL": {"Berlin", "DE"}, "STR": {"Stuttgart", "DE"},
	"AMS": {"Amsterdam", "NL"}, "BRU": {"Brussels", "BE"}, "LUX": {"Luxembourg", "LU"},
	"LHR": {"London", "GB"}, "MAN": {"Manchester", "GB"}, "EDI": {"Edinburgh", "GB"}, "DUB": {"Dublin", "IE"},
	"CDG": {"Paris", "FR"}, "MRS": {"Marseille", "FR"},
	"ZRH": {"Zurich", "CH"}, "GVA": {"Geneva", "CH"}, "VIE": {"Vienna", "AT"},
	"MXP": {"Milan", "IT"}, "FCO": {"Rome", "IT"}, "MAD": {"Madrid", "ES"}, "BCN": {"Barcelona", "ES"},
	"LIS": {"Lisbon", "PT"}, "ARN": {"Stockholm", "SE"}, "CPH": {"Copenhagen", "DK"},
	"OSL": {"Oslo", "NO"}, "HEL": {"Helsinki", "FI"}, "WAW": {"Warsaw", "PL"}, "PRG": {"Prague", "CZ"},
	"BUD": {"Budapest", "HU"}, "OTP": {"Bucharest", "RO"}, "SOF": {"Sofia", "BG"}, "ATH": {"Athens", "GR"},
	"IST": {"Istanbul", "TR"}, "KBP": {"Kyiv", "UA"}, "RIX": {"Riga", "LV"}, "VNO": {"Vilnius", "LT"},
	"TLL": {"Tallinn", "EE"}, "BEG": {"Belgrade", "RS"}, "ZAG": {"Zagreb", "HR"},
	"DXB": {"Dubai", "AE"}, "AUH": {"Abu Dhabi", "AE"}, "DOH": {"Doha", "QA"}, "BAH": {"Manama", "BH"},
	"KWI": {"Kuwait City", "KW"}, "MCT": {"Muscat", "OM"}, "TLV": {"Tel Aviv", "IL"}, "AMM": {"Amman", "JO"},
	"EVN": {"Yerevan", "AM"}, "TBS": {"Tbilisi", "GE"}, "GYD": {"Baku", "AZ"},
	"IKA": {"Tehran", "IR"}, "THR": {"Tehran", "IR"},
	"FRU": {"Bishkek", "KG"}, "ALA": {"Almaty", "KZ"},
	"BOM": {"Mumbai", "IN"}, "DEL": {"New Delhi", "IN"}, "MAA": {"Chennai", "IN"}, "BLR": {"Bangalore", "IN"},
	"SIN": {"Singapore", "SG"}, "HKG": {"Hong Kong", "HK"}, "NRT": {"Tokyo", "JP"}, "KIX": {"Osaka", "JP"},
	"ICN": {"Seoul", "KR"}, "SYD": {"Sydney", "AU"}, "MEL": {"Melbourne", "AU"},
	"JNB": {"Johannesburg", "ZA"}, "CPT": {"Cape Town", "ZA"}, "ACC": {"Accra", "GH"},
	"LOS": {"Lagos", "NG"}, "NBO": {"Nairobi", "KE"}, "CAI": {"Cairo", "EG"},
	"IAD": {"Ashburn", "US"}, "EWR": {"Newark", "US"}, "ORD": {"Chicago", "US"}, "DFW": {"Dallas", "US"},
	"LAX": {"Los Angeles", "US"}, "SJC": {"San Jose", "US"}, "SEA": {"Seattle", "US"}, "MIA": {"Miami", "US"},
	"ATL": {"Atlanta", "US"}, "YYZ": {"Toronto", "CA"}, "YVR": {"Vancouver", "CA"}, "GRU": {"São Paulo", "BR"},
}

// ColoOf is the data center named by its airport code ("FRA"); ok is false
// for one not known here.
func ColoOf(code string) (Colo, bool) {
	c, ok := colos[strings.ToUpper(strings.TrimSpace(code))]
	return c, ok
}
