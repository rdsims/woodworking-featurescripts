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
const BOARD_NAME_FEATURE_COUNTER_VARIABLE = "woodworkingBoardPartNamingFeatureCounter/";
const BOARD_NAME_PRECISION_BOUNDS = { (inch) : [0.000001, 0.001, 1] } as LengthBoundSpec;

/**
 * Names each modifiable solid part using a prefix, optional sequence number,
 * and optional thickness x width x length derived from its bounding box.
 */
annotation { "Feature Type Name" : "Board Part Naming", "Feature Name Template" : "#prefix Part Naming #featureCount" }
export const boardPartNaming = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Parts", "Filter" : EntityType.BODY && BodyType.SOLID }
        definition.parts is Query;

        annotation { "Name" : "Prefix", "Default" : "Board" }
        definition.prefix is string;

        annotation { "Name" : "Feature count", "UIHint" : UIHint.ALWAYS_HIDDEN }
        isInteger(definition.featureCount, { (unitless) : [0, 0, 100000] } as IntegerBoundSpec);

        annotation { "Name" : "Part Count", "Default" : true }
        definition.includeCount is boolean;

        annotation { "Name" : "Board Size", "Default" : true }
        definition.includeSize is boolean;

        if (definition.includeSize)
        {
            annotation { "Group Name" : "Board Size Options", "Driving Parameter" : "includeSize", "Collapsed By Default" : false }
            {
                annotation { "Name" : "Units", "Default" : "INCHES" }
                definition.units is BoardNameUnits;

                annotation { "Name" : "Precision" }
                isLength(definition.precision, BOARD_NAME_PRECISION_BOUNDS);
            }
        }
    }
    {
        if (definition.prefix == "")
            throw regenError("Enter a prefix for the part names.", ["prefix"]);

        // Give each feature instance a prefix-specific running number.
        const featureCounterName = BOARD_NAME_FEATURE_COUNTER_VARIABLE ~ definition.prefix;
        const featureCount = getVariable(context, featureCounterName, 0) + 1;
        setVariable(context, featureCounterName, featureCount);
        setFeatureComputedParameter(context, id, {
            "name" : "featureCount",
            "value" : featureCount
        });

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
            if (isQueryEmpty(context, qIntersection([partEntry.part, definition.parts])))
                continue;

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
                var bounds = minimumVolumeBoundingBox(context, partEntry.bodies);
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
 * Finds the smallest box among world-aligned and feature-aligned candidates.
 * Planar faces and their straight edges provide candidate box orientations,
 * which captures the minimum-volume box for common prismatic board parts.
 */
function minimumVolumeBoundingBox(context is Context, bodies is Query) returns Box3d
{
    var bestBounds = evBox3d(context, { "topology" : bodies });
    var bestVolume = boxVolume(bestBounds);

    const planarFaces = qGeometry(qOwnedByBody(bodies, EntityType.FACE), GeometryType.PLANE);
    const linearEdges = qGeometry(qOwnedByBody(bodies, EntityType.EDGE), GeometryType.LINE);

    for (var face in evaluateQuery(context, planarFaces))
    {
        const facePlane = evFaceTangentPlane(context, {
            "face" : face,
            "parameter" : vector(0.5, 0.5)
        });

        // Try the plane's own x direction and each straight boundary edge.
        var candidateDirections = [facePlane.x];
        const faceEdges = qIntersection([
            linearEdges,
            qAdjacent(face, AdjacencyType.EDGE, EntityType.EDGE)
        ]);

        for (var edge in evaluateQuery(context, faceEdges))
            candidateDirections = append(candidateDirections, evLine(context, { "edge" : edge }).direction);

        for (var direction in candidateDirections)
        {
            // Project the candidate axis into the face plane to keep the frame orthogonal.
            const projectedDirection = direction - dot(direction, facePlane.normal) * facePlane.normal;
            if (norm(projectedDirection) < 1e-8)
                continue;

            const xAxis = normalize(projectedDirection);
            const candidateSystem = coordSystem(facePlane.origin, xAxis, facePlane.normal);
            const candidateBounds = evBox3d(context, {
                "topology" : bodies,
                "cSys" : candidateSystem
            });

            const candidateVolume = boxVolume(candidateBounds);
            if (candidateVolume < bestVolume)
            {
                bestBounds = candidateBounds;
                bestVolume = candidateVolume;
            }
        }
    }

    return bestBounds;
}

/**
 * Returns the volume of an evaluated bounding box for comparison.
 */
function boxVolume(bounds is Box3d) returns ValueWithUnits
{
    const dimensions = bounds.maxCorner - bounds.minCorner;
    return abs(dimensions[0] * dimensions[1] * dimensions[2]);
}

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
