// Temporary type shim for offline syntax/type checks. Remove after npm ci installs real MapLibre types.
declare module "maplibre-gl" {
    const maplibregl: any;
    export default maplibregl;
}
