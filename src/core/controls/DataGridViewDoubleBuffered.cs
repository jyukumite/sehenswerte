namespace SehensWerte.Controls
{
    public class DataGridViewDoubleBuffered : DataGridView
    {
        public DataGridViewDoubleBuffered()
        {
            DoubleBuffered = true;
        }

        private const int WM_MOUSEHWHEEL = 0x020E; // wheel tilt; DataGridView ignores it by default
        private const int HorizontalWheelPixelsPerNotch = 60;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEHWHEEL && !IsCurrentCellInEditMode)
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF); // positive = tilt right
                int offset = HorizontalScrollingOffset + delta * HorizontalWheelPixelsPerNotch / 120;
                HorizontalScrollingOffset = Math.Max(0, offset); // setter clamps the upper bound
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
