FeatureScript 3112;
import(path : "onshape/std/geometry.fs", version : "3112.0");

// Units used when formatting the three board dimensions in the part name.
export enum BoardNameUnits
{
    annotation { "Name" : "Inches" }
    INCHES,
    annotation { "Name" : "Millimeters" }
    MILLIMETERS
}

const BOARD_NAME_COUNTER_ATTRIBUTE = "woodworkingBoardPartNameCounter/";
const BOARD_NAME_PRECISION_BOUNDS = { (inch) : [0.0001, 0.01, 1] } as LengthBoundSpec;

/**
 * Names each modifiable solid part using a prefix, optional sequence number,
 * and optional thickness x width x length derived from its bounding box.
 */
annotation { "Feature Type Name" : "Board Part Naming" }
export const boardPartNaming = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Prefix", "Default" : "Board" }
        definition.prefix is string;

        annotation { "Name" : "Part Count", "Default" : true }
        definition.includeCount is boolean;

        annotation { "Name" : "Board Size", "Default" : true }
        definition.includeSize is boolean;

        if (definition.includeSize)
        {
            annotation { "Name" : "Units", "Default" : "INCHES" }
            definition.units is BoardNameUnits;

            annotation { "Name" : "Precision" }
            isLength(definition.precision, BOARD_NAME_PRECISION_BOUNDS);
        }
    }
    {
        if (definition.prefix == "")
            throw regenError("Enter a prefix for the part names.", ["prefix"]);

        const parts = allSolidsAndClosedComposites(context);
        const counterAttributeName = BOARD_NAME_COUNTER_ATTRIBUTE ~ definition.prefix;

        // Continue after the largest number recorded by an earlier instance.
        var highestExistingCount = 0;
        for (var partEntry in parts)
        {
            var savedCount = getAttribute(context, {
                "entity" : partEntry.part,
                "name" : counterAttributeName
            });

            if (savedCount != undefined)
                highestExistingCount = max(highestExistingCount, savedCount);
        }

        // Preserve a part's sequence number when this feature is regenerated.
        var nextCount = highestExistingCount + 1;
        for (var partEntry in parts)
        {
            var part = partEntry.part;
            var savedCount = getAttribute(context, {
                "entity" : part,
                "name" : counterAttributeName
            });

            var partCount = savedCount;
            if (partCount == undefined)
            {
                partCount = nextCount;
                nextCount += 1;

                setAttribute(context, {
                    "entities" : part,
                    "name" : counterAttributeName,
                    "attribute" : partCount
                });
            }

            var partName = definition.prefix;
            if (definition.includeCount)
                partName ~= " " ~ toString(partCount);

            if (definition.includeSize)
            {
                var bounds = evBox3d(context, { "topology" : partEntry.bodies });
                var dimensions = sort(mapArray(bounds.maxCorner - bounds.minCorner, function(dimension)
                    {
                        return abs(dimension);
                    }), function(a, b)
                    {
                        return a - b;
                    });

                var roundedDimensions = mapArray(dimensions, function(dimension)
                    {
                        return round(dimension / definition.precision) * definition.precision;
                    });

                var sizeText = join(mapArray(roundedDimensions, function(dimension)
                    {
                        return boardNameLengthToString(dimension, definition.units);
                    }), " x ");

                partName ~= " (" ~ sizeText ~ ")";
            }

            setProperty(context, {
                "entities" : part,
                "propertyType" : PropertyType.NAME,
                "value" : partName
            });
        }
    });

/**
 * Formats a rounded length in the units selected in the feature dialog.
 */
function boardNameLengthToString(value is ValueWithUnits, units is BoardNameUnits) returns string
{
    var unitScale = units == BoardNameUnits.INCHES ? inch : millimeter;
    var unitSuffix = units == BoardNameUnits.INCHES ? "\"" : "mm";
    var numberText = toString(roundToPrecision(value / unitScale, 4));

    // Remove insignificant decimal zeroes without changing integer endings.
    if (indexOf(numberText, ".") >= 0)
    {
        numberText = replace(numberText, "0+$", "");
        numberText = replace(numberText, "\\.$", "");
    }

    return numberText ~ unitSuffix;
}
