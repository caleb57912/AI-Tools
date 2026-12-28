using System;
using System.Collections.Generic;
using System.Globalization;

// Names and types of the common DICOM tags. Files that don't state a tag's type need this list.
static class DicomNames
{
    static readonly Dictionary<uint, string[]> Known = Build();

    public static string VR(uint tag)
    {
        string[] v;
        if ((tag & 0xFFFF) == 0) return "UL";
        if ((tag >> 16 & 1) == 1 && (tag & 0xFFFF) < 0x100) return "LO";
        if ((tag & 0xFF01FFFF) == 0x60003000) return "OW";
        if ((tag & 0xFF010000) == 0x60000000 && Known.TryGetValue(tag & 0xFF01FFFF, out v)) return v[0];
        return Known.TryGetValue(tag, out v) ? v[0] : "UN";
    }

    public static string Name(uint tag)
    {
        string[] v;
        if ((tag >> 16 & 1) == 1) return "Private";
        return Known.TryGetValue(tag, out v) || Known.TryGetValue(tag & 0xFF01FFFF, out v) ? v[1] : "";
    }

    static Dictionary<uint, string[]> Build()
    {
        var map = new Dictionary<uint, string[]>();
        foreach (var line in Table.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = line.Trim().Split('|');
            if (p.Length == 3) map[uint.Parse(p[0], NumberStyles.HexNumber)] = new[] { p[1], p[2] };
        }
        return map;
    }

    const string Table = @"
00020001|OB|File Meta Version
00020002|UI|Media Storage SOP Class UID
00020003|UI|Media Storage SOP Instance UID
00020010|UI|Transfer Syntax UID
00020012|UI|Implementation Class UID
00020013|SH|Implementation Version Name
00020016|AE|Source Application Entity Title
00080005|CS|Specific Character Set
00080008|CS|Image Type
00080012|DA|Instance Creation Date
00080013|TM|Instance Creation Time
00080014|UI|Instance Creator UID
00080016|UI|SOP Class UID
00080018|UI|SOP Instance UID
00080020|DA|Study Date
00080021|DA|Series Date
00080022|DA|Acquisition Date
00080023|DA|Content Date
0008002A|DT|Acquisition DateTime
00080030|TM|Study Time
00080031|TM|Series Time
00080032|TM|Acquisition Time
00080033|TM|Content Time
00080050|SH|Accession Number
00080060|CS|Modality
00080061|CS|Modalities in Study
00080064|CS|Conversion Type
00080068|CS|Presentation Intent Type
00080070|LO|Manufacturer
00080080|LO|Institution Name
00080081|ST|Institution Address
00080090|PN|Referring Physician's Name
00080100|SH|Code Value
00080102|SH|Coding Scheme Designator
00080103|SH|Coding Scheme Version
00080104|LO|Code Meaning
00081010|SH|Station Name
00081030|LO|Study Description
00081032|SQ|Procedure Code Sequence
0008103E|LO|Series Description
00081040|LO|Institutional Department Name
00081048|PN|Physician(s) of Record
00081050|PN|Performing Physician's Name
00081060|PN|Name of Physician(s) Reading Study
00081070|PN|Operators' Name
00081080|LO|Admitting Diagnoses Description
00081090|LO|Manufacturer's Model Name
00081110|SQ|Referenced Study Sequence
00081111|SQ|Referenced Performed Procedure Step Sequence
00081115|SQ|Referenced Series Sequence
00081120|SQ|Referenced Patient Sequence
00081140|SQ|Referenced Image Sequence
00081150|UI|Referenced SOP Class UID
00081155|UI|Referenced SOP Instance UID
00081160|IS|Referenced Frame Number
00081199|SQ|Referenced SOP Sequence
00082111|ST|Derivation Description
00082144|IS|Recommended Display Frame Rate
00082112|SQ|Source Image Sequence
00082218|SQ|Anatomic Region Sequence
00089007|CS|Frame Type
00089215|SQ|Derivation Code Sequence
00100010|PN|Patient's Name
00100020|LO|Patient ID
00100021|LO|Issuer of Patient ID
00100030|DA|Patient's Birth Date
00100032|TM|Patient's Birth Time
00100040|CS|Patient's Sex
00101000|LO|Other Patient IDs
00101001|PN|Other Patient Names
00101010|AS|Patient's Age
00101020|DS|Patient's Size
00101030|DS|Patient's Weight
00101040|LO|Patient's Address
00102000|LO|Medical Alerts
00102110|LO|Allergies
00102154|SH|Patient's Telephone Numbers
00102160|SH|Ethnic Group
00102180|SH|Occupation
001021B0|LT|Additional Patient History
001021C0|US|Pregnancy Status
00104000|LT|Patient Comments
00120062|CS|Patient Identity Removed
00120063|LO|De-identification Method
00180010|LO|Contrast/Bolus Agent
00180015|CS|Body Part Examined
00180020|CS|Scanning Sequence
00180021|CS|Sequence Variant
00180022|CS|Scan Options
00180023|CS|MR Acquisition Type
00180024|SH|Sequence Name
00180040|IS|Cine Rate
00180050|DS|Slice Thickness
00180060|DS|KVP
00180080|DS|Repetition Time
00180081|DS|Echo Time
00180082|DS|Inversion Time
00180083|DS|Number of Averages
00180084|DS|Imaging Frequency
00180085|SH|Imaged Nucleus
00180086|IS|Echo Number(s)
00180087|DS|Magnetic Field Strength
00180088|DS|Spacing Between Slices
00180091|IS|Echo Train Length
00180095|DS|Pixel Bandwidth
00181000|LO|Device Serial Number
00181020|LO|Software Version(s)
00181030|LO|Protocol Name
00181040|LO|Contrast/Bolus Route
00181041|DS|Contrast/Bolus Volume
00181060|DS|Trigger Time
00181063|DS|Frame Time
00181065|DS|Frame Time Vector
00181072|TM|Radiopharmaceutical Start Time
00181074|DS|Radionuclide Total Dose
00181075|DS|Radionuclide Half Life
00181078|DT|Radiopharmaceutical Start DateTime
00181100|DS|Reconstruction Diameter
00181110|DS|Distance Source to Detector
00181111|DS|Distance Source to Patient
00181114|DS|Estimated Radiographic Magnification Factor
00181120|DS|Gantry/Detector Tilt
00181130|DS|Table Height
00181140|CS|Rotation Direction
00181150|IS|Exposure Time
00181151|IS|X-Ray Tube Current
00181152|IS|Exposure
00181160|SH|Filter Type
00181164|DS|Imager Pixel Spacing
00181170|IS|Generator Power
00181190|DS|Focal Spot(s)
00181210|SH|Convolution Kernel
00181250|SH|Receive Coil Name
00181310|US|Acquisition Matrix
00181312|CS|In-plane Phase Encoding Direction
00181314|DS|Flip Angle
00181405|IS|Relative X-ray Exposure
00181508|CS|Positioner Type
00181510|DS|Positioner Primary Angle
00181511|DS|Positioner Secondary Angle
001811A0|DS|Body Part Thickness
001811A2|DS|Compression Force
00185100|CS|Patient Position
00185101|CS|View Position
00186011|SQ|Sequence of Ultrasound Regions
00186012|US|Region Spatial Format
00186014|US|Region Data Type
00186016|UL|Region Flags
00186018|UL|Region Location Min X0
0018601A|UL|Region Location Min Y0
0018601C|UL|Region Location Max X1
0018601E|UL|Region Location Max Y1
00186024|US|Physical Units X Direction
00186026|US|Physical Units Y Direction
0018602C|FD|Physical Delta X
0018602E|FD|Physical Delta Y
00189087|FD|Diffusion b-value
00189114|SQ|MR Echo Sequence
00189345|FD|CTDIvol
0020000D|UI|Study Instance UID
0020000E|UI|Series Instance UID
00200010|SH|Study ID
00200011|IS|Series Number
00200012|IS|Acquisition Number
00200013|IS|Instance Number
00200020|CS|Patient Orientation
00200032|DS|Image Position (Patient)
00200037|DS|Image Orientation (Patient)
00200052|UI|Frame of Reference UID
00200060|CS|Laterality
00200062|CS|Image Laterality
00200100|IS|Temporal Position Identifier
00201002|IS|Images in Acquisition
00201040|LO|Position Reference Indicator
00201041|DS|Slice Location
00204000|LT|Image Comments
00209056|SH|Stack ID
00209057|UL|In-Stack Position Number
00209111|SQ|Frame Content Sequence
00209113|SQ|Plane Position Sequence
00209116|SQ|Plane Orientation Sequence
00209157|UL|Dimension Index Values
00280002|US|Samples per Pixel
00280004|CS|Photometric Interpretation
00280006|US|Planar Configuration
00280008|IS|Number of Frames
00280009|AT|Frame Increment Pointer
00280010|US|Rows
00280011|US|Columns
00280030|DS|Pixel Spacing
00280034|IS|Pixel Aspect Ratio
00280051|CS|Corrected Image
00280100|US|Bits Allocated
00280101|US|Bits Stored
00280102|US|High Bit
00280103|US|Pixel Representation
00280106|US|Smallest Image Pixel Value
00280107|US|Largest Image Pixel Value
00280120|US|Pixel Padding Value
00280121|US|Pixel Padding Range Limit
00280300|CS|Quality Control Image
00280301|CS|Burned In Annotation
00280A02|CS|Pixel Spacing Calibration Type
00280A04|LO|Pixel Spacing Calibration Description
00281040|CS|Pixel Intensity Relationship
00281050|DS|Window Center
00281051|DS|Window Width
00281052|DS|Rescale Intercept
00281053|DS|Rescale Slope
00281054|LO|Rescale Type
00281055|LO|Window Explanation
00281056|CS|VOI LUT Function
00281101|US|Red Palette Descriptor
00281102|US|Green Palette Descriptor
00281103|US|Blue Palette Descriptor
00281201|OW|Red Palette Data
00281202|OW|Green Palette Data
00281203|OW|Blue Palette Data
00282110|CS|Lossy Image Compression
00282112|DS|Lossy Image Compression Ratio
00282114|CS|Lossy Image Compression Method
00283000|SQ|Modality LUT Sequence
00283002|US|LUT Descriptor
00283003|LO|LUT Explanation
00283004|LO|Modality LUT Type
00283006|OW|LUT Data
00283010|SQ|VOI LUT Sequence
00289110|SQ|Pixel Measures Sequence
00289132|SQ|Frame VOI LUT Sequence
00289145|SQ|Pixel Value Transformation Sequence
00321032|PN|Requesting Physician
00321060|LO|Requested Procedure Description
00321064|SQ|Requested Procedure Code Sequence
00380500|LO|Patient State
00400244|DA|Performed Procedure Step Start Date
00400245|TM|Performed Procedure Step Start Time
00400253|SH|Performed Procedure Step ID
00400254|LO|Performed Procedure Step Description
00400260|SQ|Performed Protocol Code Sequence
00400275|SQ|Request Attributes Sequence
00400318|CS|Organ Exposed
004008EA|SQ|Measurement Units Code Sequence
0040A040|CS|Value Type
0040A043|SQ|Concept Name Code Sequence
0040A120|DT|DateTime
0040A121|DA|Date
0040A122|TM|Time
0040A123|PN|Person Name
0040A124|UI|UID
0040A160|UT|Text Value
0040A168|SQ|Concept Code Sequence
0040A300|SQ|Measured Value Sequence
0040A30A|DS|Numeric Value
0040A730|SQ|Content Sequence
00420010|ST|Document Title
00420012|LO|MIME Type of Encapsulated Document
00420011|OB|Encapsulated Document
00540016|SQ|Radiopharmaceutical Information Sequence
00540081|US|Number of Slices
00541000|CS|Series Type
00541001|CS|Units
00541102|CS|Decay Correction
00541300|DS|Frame Reference Time
00541321|DS|Decay Factor
00880200|SQ|Icon Image Sequence
52009229|SQ|Shared Functional Groups Sequence
52009230|SQ|Per-frame Functional Groups Sequence
60000010|US|Overlay Rows
60000011|US|Overlay Columns
60000015|IS|Number of Frames in Overlay
60000040|CS|Overlay Type
60000050|SS|Overlay Origin
60000051|US|Image Frame Origin
60000100|US|Overlay Bits Allocated
60000102|US|Overlay Bit Position
60003000|OW|Overlay Data
7FE00010|OW|Pixel Data";
}
