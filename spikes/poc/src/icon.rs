//! Draws one tray icon: a shape, a pie wedge for the fill and a centred glyph. Colours are
//! arbitrary; the layout follows `Tray/IconRenderer.cs`.

use std::sync::OnceLock;

use ab_glyph::{Font, FontVec, PxScale};
use tiny_skia::{Color, FillRule, Mask, Paint, Path, PathBuilder, Pixmap, Rect, Transform};

const FONT_FILE: &str = r"C:\Windows\Fonts\segoeuib.ttf";
const GLYPH_RATIO: f32 = 0.60;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Shape {
    Circle,
    RoundedSquare,
}

/// Straight (not premultiplied) RGBA, `size_px * size_px * 4` bytes.
pub fn render(glyph: char, fill: f32, shape: Shape, size_px: u32) -> Vec<u8> {
    let Some(mut pixmap) = Pixmap::new(size_px, size_px) else {
        log::error!("cannot create a {size_px} px icon");
        return vec![0; (size_px * size_px * 4) as usize];
    };
    if let Some(path) = shape_path(shape, size_px as f32) {
        draw_shape(&mut pixmap, &path, fill.clamp(0.0, 1.0), shape);
    }
    let mut rgba: Vec<u8> = pixmap
        .pixels()
        .iter()
        .flat_map(|p| {
            let c = p.demultiply();
            [c.red(), c.green(), c.blue(), c.alpha()]
        })
        .collect();
    if let Some(font) = font() {
        draw_glyph(&mut rgba, size_px, font, glyph);
    }
    rgba
}

/// The outline, inset by 1/32 of the size so the antialiased circle stays clear of the corners.
fn shape_path(shape: Shape, size: f32) -> Option<Path> {
    let inset = size / 32.0;
    let (near, far) = (inset, size - inset);
    match shape {
        Shape::Circle => PathBuilder::from_circle(size / 2.0, size / 2.0, size / 2.0 - inset),
        Shape::RoundedSquare => {
            let r = (far - near) * 0.22;
            // Control point distance that makes a cubic look like a quarter circle.
            let k = r * 0.5523;
            let mut b = PathBuilder::new();
            b.move_to(near + r, near);
            b.line_to(far - r, near);
            b.cubic_to(far - r + k, near, far, near + r - k, far, near + r);
            b.line_to(far, far - r);
            b.cubic_to(far, far - r + k, far - r + k, far, far - r, far);
            b.line_to(near + r, far);
            b.cubic_to(near + r - k, far, near, far - r + k, near, far - r);
            b.line_to(near, near + r);
            b.cubic_to(near, near + r - k, near + r - k, near, near + r, near);
            b.close();
            b.finish()
        }
    }
}

/// A translucent shape for the unused part and a solid wedge from 12 o'clock for the fill.
fn draw_shape(pixmap: &mut Pixmap, path: &Path, fill: f32, shape: Shape) {
    let (r, g, b) = match shape {
        Shape::Circle => (40, 120, 215),
        Shape::RoundedSquare => (48, 150, 80),
    };
    let mut paint = Paint { anti_alias: true, ..Paint::default() };
    paint.set_color(Color::from_rgba8(r, g, b, 110));
    pixmap.fill_path(path, &paint, FillRule::Winding, Transform::identity(), None);

    if fill <= 0.0 {
        return;
    }
    paint.set_color(Color::from_rgba8(r, g, b, 255));
    let size = pixmap.width() as f32;
    let centre = size / 2.0;
    let wedge = if fill >= 1.0 {
        Rect::from_xywh(0.0, 0.0, size, size).map(PathBuilder::from_rect)
    } else {
        // A polygon reaching well outside the icon; the shape mask trims it.
        let mut builder = PathBuilder::new();
        builder.move_to(centre, centre);
        for step in 0..=64 {
            let angle = std::f32::consts::TAU * fill * step as f32 / 64.0;
            builder.line_to(centre + size * angle.sin(), centre - size * angle.cos());
        }
        builder.close();
        builder.finish()
    };
    let mask = Mask::new(pixmap.width(), pixmap.height()).map(|mut mask| {
        mask.fill_path(path, FillRule::Winding, true, Transform::identity());
        mask
    });
    if let (Some(wedge), Some(mask)) = (wedge, mask) {
        pixmap.fill_path(&wedge, &paint, FillRule::Winding, Transform::identity(), Some(&mask));
    }
}

/// Loaded once. `None` (logged once) leaves the icons without a glyph.
fn font() -> Option<&'static FontVec> {
    static FONT: OnceLock<Option<FontVec>> = OnceLock::new();
    FONT.get_or_init(|| {
        std::fs::read(FONT_FILE)
            .map_err(|e| e.to_string())
            .and_then(|bytes| FontVec::try_from_vec(bytes).map_err(|e| e.to_string()))
            .map_err(|e| log::error!("loading {FONT_FILE} failed, icons have no glyph: {e}"))
            .ok()
    })
    .as_ref()
}

/// Blends the glyph in white, its ink box centred in the icon.
fn draw_glyph(rgba: &mut [u8], size: u32, font: &FontVec, glyph: char) {
    // ab_glyph scales by line height, GDI+ pixel fonts by em size.
    let Some(units_per_em) = font.units_per_em() else { return };
    let scale = PxScale::from(size as f32 * GLYPH_RATIO * font.height_unscaled() / units_per_em);
    let Some(outline) = font.outline_glyph(font.glyph_id(glyph).with_scale(scale)) else { return };
    let bounds = outline.px_bounds();
    let left = ((size as f32 - bounds.width()) / 2.0).round() as i32;
    let top = ((size as f32 - bounds.height()) / 2.0).round() as i32;
    outline.draw(|x, y, coverage| {
        let (x, y) = (left + x as i32, top + y as i32);
        if x < 0 || y < 0 || x >= size as i32 || y >= size as i32 {
            return;
        }
        let i = ((y as u32 * size + x as u32) * 4) as usize;
        blend_white(&mut rgba[i..i + 4], coverage.clamp(0.0, 1.0));
    });
}

/// "White over `pixel`" on straight alpha.
fn blend_white(pixel: &mut [u8], coverage: f32) {
    let under = pixel[3] as f32 / 255.0;
    let alpha = coverage + under * (1.0 - coverage);
    if alpha <= 0.0 {
        return;
    }
    for channel in &mut pixel[..3] {
        let value = (255.0 * coverage + *channel as f32 * under * (1.0 - coverage)) / alpha;
        *channel = value.round() as u8;
    }
    pixel[3] = (alpha * 255.0).round() as u8;
}

#[cfg(test)]
mod tests {
    use super::*;

    fn alpha(bitmap: &[u8], size: u32, x: u32, y: u32) -> u8 { bitmap[((y * size + x) * 4 + 3) as usize] }

    #[test]
    fn bitmap_has_the_requested_size() {
        for size in [16, 20, 24, 32] { assert_eq!(render('5', 0.5, Shape::Circle, size).len(), (size * size * 4) as usize); }
    }

    #[test]
    fn the_two_shapes_differ_near_the_corner() {
        // (4,4) at 32 px lies outside a circle and inside a square with a small corner radius.
        assert_eq!(alpha(&render('7', 1.0, Shape::Circle, 32), 32, 4, 4), 0);
        assert!(alpha(&render('7', 1.0, Shape::RoundedSquare, 32), 32, 4, 4) > 0);
    }

    #[test]
    fn the_three_glyphs_draw_different_pixels() {
        let a = render('5', 0.0, Shape::Circle, 32); let b = render('7', 0.0, Shape::Circle, 32); let c = render('—', 0.0, Shape::Circle, 32);
        assert!(a != b && b != c && a != c);
    }
}
